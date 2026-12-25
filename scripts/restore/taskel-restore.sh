#!/usr/bin/env bash
# Puts back one of Taskel's daily backups, on Linux:
#
#   sudo bash taskel-restore.sh /mnt/backup/taskel/taskel-2026-12-25_02-00-04
#
# The copy is checked and restored beside the current database first. Only then do the two change places, and the
# current one is kept under another name, so nothing is lost if the wrong copy was chosen.
#
# Runs PostgreSQL's programs as the system user postgres. For a database on another server, set PGHOST (and PGPORT,
# PGUSER, PGPASSWORD or ~/.pgpass) for an account that can create databases; run it as "sudo -E" to pass them on.
set -euo pipefail

DATABASE=taskel
OWNER=taskel
ATTACHMENTS=/var/lib/taskel/attachments
SERVICE=taskel
YES=
COPY=

usage() {
  cat <<'TEXT'
Folosire: sudo bash taskel-restore.sh [opțiuni] FOLDERUL-COPIEI

  --database NUME      baza de date (implicit: taskel)
  --owner NUME         contul PostgreSQL al aplicației (implicit: taskel)
  --attachments CALE   folderul fișierelor atașate (implicit: /var/lib/taskel/attachments)
  --service NUME       serviciul systemd; gol dacă îl oprești și îl pornești tu (implicit: taskel)
  --yes                nu mai cere confirmarea
TEXT
}

fail() { echo "EROARE: $*" >&2; exit 1; }

while [ $# -gt 0 ]; do
  case $1 in
    --database|--owner|--attachments|--service)
      [ $# -ge 2 ] || fail "lipsește valoarea pentru $1"
      case $1 in
        --database) DATABASE=$2 ;;
        --owner) OWNER=$2 ;;
        --attachments) ATTACHMENTS=$2 ;;
        --service) SERVICE=$2 ;;
      esac
      shift 2 ;;
    --yes) YES=1; shift ;;
    -h|--help) usage; exit 0 ;;
    -*) usage >&2; fail "opțiune necunoscută: $1" ;;
    *) [ -z "$COPY" ] || fail "dă un singur folder"; COPY=$1; shift ;;
  esac
done
[ -n "$COPY" ] || { usage >&2; exit 1; }
# They become part of SQL commands.
for name in "$DATABASE" "$OWNER"; do
  [[ $name =~ ^[A-Za-z_][A-Za-z0-9_-]{0,39}$ ]] || fail "nume nepermis: $name"
done

# As postgres on this server, or as the account in PG* on another one.
pg() {
  if [ -n "${PGHOST:-}" ]; then "$@"
  # Not from the current folder, which postgres may not be allowed to open.
  else (cd / && sudo -u postgres "$@"); fi
}
sql() { pg psql -X -q -v ON_ERROR_STOP=1 -d postgres -Atc "$1"; }

# --- Is the copy whole? ---
[ -d "$ATTACHMENTS" ] || fail "folderul fișierelor atașate, $ATTACHMENTS, nu există; dă-l pe cel corect cu --attachments sau creează-l întâi"
[ -d "$COPY" ] || fail "folderul $COPY nu există sau nu poate fi citit"
COPY=$(cd "$COPY" && pwd)
FILES=$(dirname "$COPY")/files
case $COPY in *.partial) fail "copia aceasta nu a fost terminată; alege alta" ;; esac
for file in database.dump files.txt backup.json; do
  [ -f "$COPY/$file" ] || fail "în $COPY lipsește $file; nu este o copie Taskel întreagă"
done
echo "Verific copia $(basename "$COPY")…"
pg_restore --file=/dev/null "$COPY/database.dump" || fail "copia bazei de date nu poate fi citită; alege alta"
count=0
while IFS= read -r file || [ -n "$file" ]; do
  file=${file%$'\r'}
  [ -n "$file" ] || continue
  [[ $file =~ ^[0-9a-fA-F]{32}$ ]] || fail "files.txt conține un nume neașteptat: $file"
  [ -f "$FILES/$file" ] || fail "lipsește fișierul $FILES/$file; alege altă copie"
  count=$((count + 1))
done < "$COPY/files.txt"
echo "Copia este întreagă. Fișiere atașate: $count."

[ "$(sql "SELECT count(*) FROM pg_roles WHERE rolname = '$OWNER'")" = 1 ] || fail "contul PostgreSQL $OWNER nu există; creează-l întâi (vezi ghidul de instalare)"
exists=$(sql "SELECT count(*) FROM pg_database WHERE datname = '$DATABASE'")

stamp=$(date +%Y%m%d_%H%M%S)
new="${DATABASE}_nou_$stamp"
old="${DATABASE}_inainte_$stamp"

echo
echo "Datele din Taskel se înlocuiesc cu cele din copia $(basename "$COPY")."
echo "Ce s-a lucrat după acea copie nu va mai apărea în aplicație."
[ "$exists" = 0 ] || echo "Baza de acum se păstrează cu numele $old."
if [ -z "$YES" ]; then
  read -r -p "Scrie DA ca să continui: " answer
  [ "$answer" = DA ] || { echo "Nu am schimbat nimic."; exit 1; }
fi

# --- Restore beside, then change places ---
stopped=
moved=
switched=
finish() {
  code=$?
  trap - EXIT
  if [ "$code" -ne 0 ] && [ -z "$switched" ]; then
    echo "Restaurarea nu a reușit. Datele din Taskel au rămas cum erau." >&2
    [ -z "$moved" ] || sql "ALTER DATABASE \"$old\" RENAME TO \"$DATABASE\"" || echo "Baza de date a rămas cu numele $old; redenumește-o în $DATABASE." >&2
    sql "DROP DATABASE IF EXISTS \"$new\"" || true
  fi
  if [ -n "$stopped" ]; then
    echo "Pornesc serviciul $SERVICE…"
    systemctl start "$SERVICE" || { echo "Serviciul nu a pornit; vezi: journalctl -u $SERVICE" >&2; code=1; }
  fi
  exit "$code"
}
trap finish EXIT

echo "Restaurez baza de date…"
sql "CREATE DATABASE \"$new\" OWNER \"$OWNER\" TEMPLATE template0"
# Through a pipe: postgres may not be allowed to read the folder.
pg pg_restore --exit-on-error --no-owner --role="$OWNER" -d "$new" < "$COPY/database.dump"

if [ -n "$SERVICE" ]; then
  echo "Opresc serviciul $SERVICE…"
  stopped=1
  systemctl stop "$SERVICE"
fi

echo "Copiez fișierele…"
while IFS= read -r file || [ -n "$file" ]; do
  file=${file%$'\r'}
  [ -n "$file" ] || continue
  # Under another name until it is whole. A file never changes, so one with the same size is the same.
  if [ "$(stat -c %s "$ATTACHMENTS/$file" 2>/dev/null)" != "$(stat -c %s "$FILES/$file")" ]; then
    cp "$FILES/$file" "$ATTACHMENTS/$file.partial"
    chown --reference="$ATTACHMENTS" "$ATTACHMENTS/$file.partial"
    mv -f "$ATTACHMENTS/$file.partial" "$ATTACHMENTS/$file"
  fi
done < "$COPY/files.txt"

if [ "$exists" != 0 ]; then
  sql "ALTER DATABASE \"$DATABASE\" RENAME TO \"$old\"" || fail "baza de date este încă folosită; oprește Taskel și încearcă din nou"
  moved=1
fi
sql "ALTER DATABASE \"$new\" RENAME TO \"$DATABASE\"" || fail "baza restaurată nu a putut lua locul celei vechi"
switched=1

echo
echo "Gata: Taskel are datele din copia $(basename "$COPY")."
if [ "$exists" != 0 ]; then
  echo "După ce verifici aplicația, poți șterge baza veche:"
  if [ -n "${PGHOST:-}" ]; then echo "  dropdb $old"; else echo "  sudo -u postgres dropdb $old"; fi
fi
