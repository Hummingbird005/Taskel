using System.Net;

namespace Taskel.Api.Email;

/// <summary>
/// The Soft look of Taskel's emails: the cream background, raised card, pills and coral button of the Soft theme,
/// written as inline styles in tables so that mail programs keep them. Outlook for Windows ignores shadows and
/// rounded corners; the thin borders keep the card and pills readable there.
/// </summary>
internal static class SoftMail
{
    public const string Font = "font-family:Inter,Segoe UI,Arial,sans-serif";
    public const string Ink = "#1c1c1e";
    public const string Muted = "#64625d";
    public const string Faint = "#8a877f";
    public const string Cream = "#efeeea";
    public const string Paper = "#f5f4f0";
    public const string Edge = "#e6e4df";
    public const string Coral = "#e85a3c";
    public const string CoralInk = "#b13d1d";
    public const string Danger = "#b42318";
    public const string Go = "#0f6b4f";
    public const string Mail = "#2b7bd6";
    public const string MailInk = "#1f5fa8";

    public const string Raised = "box-shadow:12px 12px 24px rgba(174,172,165,.45),-12px -12px 24px rgba(255,255,255,.9)";
    public const string RaisedSm = "box-shadow:6px 6px 12px rgba(174,172,165,.45),-6px -6px 12px rgba(255,255,255,.9)";
    public const string RaisedXs = "box-shadow:3px 3px 6px rgba(174,172,165,.45),-3px -3px 6px rgba(255,255,255,.9)";
    public const string Inset = "box-shadow:inset 3px 3px 6px rgba(174,172,165,.45),inset -3px -3px 6px rgba(255,255,255,.9)";

    /// <summary>The colours of a pill: plain (raised cream), alert, done, email, accent, quiet.</summary>
    public enum Tone { Plain, Alert, Done, Email, Accent, Quiet }

    public static string E(string text) => WebUtility.HtmlEncode(text);

    public static string Lines(string text) => E(text.Trim()).Replace("\r\n", "\n").Replace("\n", "<br>");

    /// <summary>A rounded label; the text is encoded here.</summary>
    public static string Pill(string text, Tone tone = Tone.Plain, bool small = false)
    {
        var size = small ? "padding:1px 9px;font-size:11.5px;font-weight:600" : "padding:4px 12px;font-size:12.5px;font-weight:500";
        var colours = tone switch
        {
            Tone.Alert => "background:rgba(180,35,24,.1);color:" + Danger + ";font-weight:600",
            Tone.Done => "background:rgba(15,107,79,.12);color:" + Go,
            Tone.Email => "background:rgba(43,123,214,.12);color:" + MailInk,
            Tone.Accent => "background:rgba(232,90,60,.14);color:" + CoralInk + ";font-weight:600",
            Tone.Quiet => "background:rgba(28,28,30,.07);color:" + Muted,
            _ => $"background:{Cream};border:1px solid {Edge};color:{Ink};{RaisedXs}"
        };
        return $"<span style=\"display:inline-block;{size};border-radius:9999px;{colours};white-space:nowrap\">{E(text)}</span>";
    }

    /// <summary>The round coral mark with a tick, Taskel's logo in the emails.</summary>
    public static string Logo(int size = 26) =>
        $"<span style=\"display:inline-block;width:{size}px;height:{size}px;line-height:{size}px;border-radius:50%;background:{Coral};"
        + $"color:{Ink};text-align:center;font-size:13px;vertical-align:middle\">&#10003;</span>";

    /// <summary>Up to two initials of a name, for the small round avatar next to a message.</summary>
    public static string Initials(string name)
    {
        var parts = name.Split([' ', '.', '@', '-', '_'], StringSplitOptions.RemoveEmptyEntries);
        var initials = string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
        return initials.Length == 0 ? "?" : initials;
    }
}
