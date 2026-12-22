namespace Taskel.Api.Data;

/// <summary>Helpers for case-insensitive comparisons that PostgreSQL runs (ILIKE).</summary>
public static class Like
{
    /// <summary>
    /// A pattern that matches <paramref name="value"/> exactly, ignoring case: its wildcard and escape
    /// characters are escaped, so <c>EF.Functions.ILike(column, Like.Exactly(value))</c> means "equal, any case".
    /// </summary>
    public static string Exactly(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    // Letters with diacritics and their plain forms, position by position, for searching names:
    // "stefan" finds "Ștefan". Both cedilla and comma forms of Ș and Ț are listed. Used by the users'
    // SearchText column (translate() in PostgreSQL) and by Fold, for the text searched for.
    public const string Accented = "ĂÂÎȘŞȚŢÁÀÄÉÈËÍÏÓÖÚÜÇăâîșşțţáàäéèëíïóöúüç";
    public const string Plain = "AAISSTTAAAEEEIIOOUUCaaissttaaaeeeiioouuc";

    /// <summary>The text with its diacritics replaced, as in <see cref="Accented"/> and <see cref="Plain"/>.</summary>
    public static string Fold(string value)
    {
        var chars = value.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var at = Accented.IndexOf(chars[i]);
            if (at >= 0) chars[i] = Plain[at];
        }
        return new string(chars);
    }
}
