namespace Taskel.Api.Audit;

/// <summary>The audit log in Romanian, for the Jurnal page and its export, so both always say the same.</summary>
public static class AuditText
{
    /// <summary>The actions one can filter by, in groups.</summary>
    public static readonly IReadOnlyList<(string Group, IReadOnlyList<(string Action, string Text)> Actions)> Actions =
    [
        ("Conectare", [(AuditActions.SignIn, "Conectare"), (AuditActions.SignOut, "Deconectare")]),
        ("Conturi",
        [
            (AuditActions.AccountCreated, "Cont creat"), (AuditActions.AccountUpdated, "Cont modificat"),
            (AuditActions.AccountLeft, "Marcat ca plecat"), (AuditActions.AccountReactivated, "Cont reactivat"),
            (AuditActions.AbsenceSet, "Concediu setat de manager"), (AuditActions.AbsenceEnded, "Concediu încheiat de manager")
        ]),
        ("Setări",
        [
            (AuditActions.SettingsUpdated, "Setări modificate"), (AuditActions.SettingsReset, "Revenire la configurația serverului"),
            (AuditActions.DirectorySynced, "Sincronizare Active Directory"), (AuditActions.KeycloakImported, "Import din Keycloak"),
            (AuditActions.BackupStarted, "Copie de siguranță pornită manual")
        ]),
        ("Tokenuri API",
        [
            (AuditActions.TokenCreated, "Token creat"), (AuditActions.TokenExtended, "Token prelungit"),
            (AuditActions.TokenRevoked, "Token revocat"), (AuditActions.TokenExpired, "Token expirat șters")
        ]),
        ("Fișiere",
        [
            (AuditActions.FileAdded, "Fișier adăugat"), (AuditActions.FileDownloaded, "Fișier descărcat"),
            (AuditActions.FileOpened, "Fișier deschis"), (AuditActions.FileDeleted, "Fișier șters")
        ]),
        ("Proiecte",
        [
            (AuditActions.ProjectCreated, "Proiect creat"), (AuditActions.ProjectUpdated, "Proiect modificat"),
            (AuditActions.ProjectMemberReplaced, "Membru înlocuit în proiect"), (AuditActions.ProjectClosed, "Proiect închis"),
            (AuditActions.ProjectReopened, "Proiect redeschis"), (AuditActions.ProjectDeleted, "Proiect șters"),
            (AuditActions.ProjectExported, "Proiect exportat")
        ]),
        ("Grupuri",
        [
            (AuditActions.GroupCreated, "Grup creat"), (AuditActions.GroupUpdated, "Grup modificat"), (AuditActions.GroupDeleted, "Grup șters")
        ]),
        ("Task-uri",
        [
            (AuditActions.TasksReassigned, "Task-uri realocate"), (AuditActions.TaskCreatorChanged, "Creator nou la task-uri"),
            (AuditActions.TaskDeleted, "Task șters")
        ]),
        ("Jurnal", [(AuditActions.LogExported, "Jurnal exportat"), (AuditActions.LogCleaned, "Înregistrări vechi șterse")]),
    ];

    private static readonly Dictionary<string, string> ActionTexts =
        Actions.SelectMany(g => g.Actions).ToDictionary(a => a.Action, a => a.Text);

    private static readonly Dictionary<string, string> Reasons = new()
    {
        ["unknown-account"] = "Cont necunoscut",
        ["wrong-password"] = "Parolă greșită",
        ["too-many-attempts"] = "Prea multe parole greșite",
        ["no-local-password"] = "Contul nu are parolă în Taskel",
        ["account-deactivated"] = "Cont dezactivat",
        ["setup-code"] = "Cod de instalare lipsă sau greșit",
        ["wrong-credentials"] = "Utilizator sau parolă greșită",
        ["directory-unavailable"] = "Active Directory nu răspunde",
        ["email-taken"] = "Adresa aparține altui cont",
        ["keycloak-email-taken"] = "Adresa aparține altui cont",
        ["keycloak-email-unverified"] = "Adresă neverificată în Keycloak",
        ["keycloak-role"] = "Fără rolul obligatoriu în Keycloak",
        ["keycloak-no-email"] = "Keycloak nu a trimis o adresă de email",
        ["above-safety-limit"] = "Peste pragul de siguranță",
        ["sync-failed"] = "Sincronizarea nu a reușit",
    };

    private static readonly Dictionary<string, string> SettingsNames = new()
    {
        ["email"] = "Server de email",
        ["directory"] = "Active Directory",
        ["keycloak"] = "Keycloak",
        ["attachments"] = "Fișiere atașate",
        ["audit"] = "Jurnal de audit",
        ["tokens"] = "Token-uri API",
        ["backups"] = "Copii de siguranță",
    };

    // As the settings panels name them; a field missing here is shown by its own name.
    private static readonly Dictionary<string, string> Fields = new()
    {
        ["email"] = "Email",
        ["name"] = "Nume",
        ["role"] = "Rol",
        ["isAdmin"] = "Administrator",
        ["department"] = "Departament",
        ["canManageProjects"] = "Rolul Proiecte",
        ["signInWith"] = "Conectare prin",
        ["owner"] = "Proprietar",
        ["smtp.host"] = "Server SMTP",
        ["smtp.port"] = "Port",
        ["smtp.username"] = "Utilizator",
        ["smtp.password"] = "Parolă",
        ["smtp.fromAddress"] = "Adresa expeditorului",
        ["smtp.fromName"] = "Numele expeditorului",
        ["smtp.requireTls"] = "Conexiune criptată (TLS)",
        ["notifications.enabled"] = "Notificări prin email",
        ["notifications.publicUrl"] = "Adresa aplicației",
        ["enabled"] = "Conectare permisă",
        ["host"] = "Controler de domeniu",
        ["port"] = "Port",
        ["security"] = "Securitate",
        ["domain"] = "Domeniu",
        ["baseDn"] = "Unde se caută utilizatorii (Base DN)",
        ["requiredGroupDn"] = "Grup obligatoriu",
        ["departmentAttribute"] = "Atributul departamentului",
        ["managerGroupDn"] = "Grupul managerilor",
        ["adminGroupDn"] = "Grupul administratorilor",
        ["syncGroups"] = "Aducerea grupurilor",
        ["groupsBaseDn"] = "Doar grupurile din",
        ["timeoutSeconds"] = "Timp de așteptare (secunde)",
        ["syncEnabled"] = "Sincronizare automată",
        ["syncUsername"] = "Cont de serviciu",
        ["syncPassword"] = "Parola contului de serviciu",
        ["syncIntervalHours"] = "Interval de sincronizare (ore)",
        ["syncMaxChangesPercent"] = "Prag de siguranță (%)",
        ["authority"] = "Adresa realm-ului",
        ["clientId"] = "Client ID",
        ["clientSecret"] = "Secretul clientului",
        ["displayName"] = "Textul butonului",
        ["requireHttpsMetadata"] = "HTTPS obligatoriu",
        ["requiredRole"] = "Rol obligatoriu",
        ["adminRole"] = "Rolul administratorilor",
        ["managerRole"] = "Rolul managerilor",
        ["departmentClaim"] = "Claim-ul departamentului",
        ["groupsClaim"] = "Claim-ul grupurilor",
        ["maxFileSizeMb"] = "Mărimea maximă (MB)",
        ["checked"] = "Verificate",
        ["updated"] = "Actualizate",
        ["moved"] = "Mutate",
        ["left"] = "Plecate",
        ["reactivated"] = "Reactivate",
        ["created"] = "Create",
        ["skipped"] = "Omise",
        ["keepMonths"] = "Păstrarea înregistrărilor",
        ["validMonths"] = "Valabilitatea tokenurilor",
        ["tokensShortened"] = "Tokenuri scurtate",
        ["expiresOn"] = "Expiră pe",
        ["backupTime"] = "Ora copiei zilnice",
        ["keepDaily"] = "Copii zilnice păstrate",
        ["keepWeekly"] = "Copii săptămânale păstrate",
        ["keepMonthly"] = "Copii lunare păstrate",
        ["fileOfTask"] = "Task creat de",
        ["fileOfProject"] = "Proiect",
        ["project"] = "Proiect",
        ["description"] = "Descriere",
        ["lead"] = "Responsabil",
        ["startDate"] = "Început",
        ["endDate"] = "Sfârșit",
        ["leave"] = "Concediu",
        ["substitute"] = "Înlocuitor",
        ["member"] = "Membru",
        ["members"] = "Membri",
        ["membersAdded"] = "Membri adăugați",
        ["membersRemoved"] = "Membri scoși",
        ["groups"] = "Grupuri",
        ["groupsAdded"] = "Grupuri adăugate",
        ["groupsRemoved"] = "Grupuri scoase",
        ["tasks"] = "Task-uri",
        ["takenFrom"] = "De la",
        ["toGroup"] = "Înapoi în grupul",
        ["creator"] = "Creator",
        ["holder"] = "La",
        ["createdOn"] = "Creat pe",
        ["files"] = "Fișiere",
        ["olderThan"] = "Mai vechi de",
        ["format"] = "Format",
        ["rows"] = "Rânduri",
        ["filter.person"] = "Persoană",
        ["filter.action"] = "Acțiune",
        ["filter.result"] = "Rezultat",
        ["filter.from"] = "De la",
        ["filter.to"] = "Până la",
        ["filter.search"] = "Căutare",
    };

    public static string Action(string action) => ActionTexts.GetValueOrDefault(action, action);
    public static bool IsAction(string action) => ActionTexts.ContainsKey(action);
    public static string? Reason(string? reason) => reason is null ? null : Reasons.GetValueOrDefault(reason, reason);
    public static string Field(string field) => Fields.GetValueOrDefault(field, field);

    public static string Result(AuditResult result) => result switch
    {
        AuditResult.Succeeded => "Reușit",
        AuditResult.Failed => "Eșuat",
        _ => "Refuzat"
    };

    public static string Actor(AuditEntry entry) => entry.Actor switch
    {
        AuditActor.System => "Sistem",
        AuditActor.Anonymous => "Neconectat",
        _ => entry.ActorName ?? "Cont necunoscut"
    };

    public static string? Via(string? via) => via switch
    {
        AuditVia.Local => "Cont local",
        AuditVia.Directory => "Active Directory",
        AuditVia.Keycloak => "Keycloak",
        _ => via
    };

    public static string? Target(AuditEntry entry) => entry.TargetType switch
    {
        AuditTargets.Settings => SettingsNames.GetValueOrDefault(entry.TargetName ?? "", entry.TargetName ?? ""),
        AuditTargets.Token => $"Tokenul „{entry.TargetName}”",
        AuditTargets.File => $"Fișierul „{entry.TargetName}”",
        AuditTargets.Project => $"Proiectul „{entry.TargetName}”",
        AuditTargets.Group => $"Grupul „{entry.TargetName}”",
        _ => entry.TargetName
    };

    /// <summary>A changed value as the interface names it: a role, yes or no, a way of signing in.</summary>
    public static string? Value(string field, string? value) => (field, value) switch
    {
        ("role", "user") => "Utilizator",
        ("role", "manager") => "Manager",
        // Until administrators were apart from roles.
        ("role", "admin") => "Administrator",
        ("signInWith", _) => Via(value),
        ("filter.action", not null) => Action(value),
        ("keepMonths", not null) => Period(value, "Nu se șterg niciodată"),
        ("validMonths", not null) => Period(value, "Nu expiră niciodată"),
        ("expiresOn", "never") => "niciodată",
        ("isAdmin" or "canManageProjects" or "enabled" or "syncGroups" or "syncEnabled" or "requireHttpsMetadata" or "smtp.requireTls"
            or "notifications.enabled", "true" or "false") => value == "true" ? "Da" : "Nu",
        _ => value
    };

    private static string Period(string value, string never)
    {
        if (!int.TryParse(value, out var months)) return never;
        var (count, one, many) = months % 12 == 0 ? (months / 12, "an", "ani") : (months, "lună", "luni");
        return count == 1 ? $"1 {one}" : count % 100 is >= 1 and <= 19 ? $"{count} {many}" : $"{count} de {many}";
    }

    /// <summary>One change in a line of text: "Departament: Vânzări → Marketing".</summary>
    public static string Line(AuditChange change)
    {
        var field = Field(change.Field);
        if (change.Secret is not null) return $"{field}: {Secret(change.Secret)}";
        var (from, to) = (Value(change.Field, change.From), Value(change.Field, change.To));
        return from is null ? $"{field}: {to}" : $"{field}: {from} → {to ?? "(gol)"}";
    }

    public static string? Secret(string? secret) => secret switch { "changed" => "schimbat", "removed" => "șters", _ => secret };
}
