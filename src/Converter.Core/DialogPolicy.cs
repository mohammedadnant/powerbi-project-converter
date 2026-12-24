using System.Text;

namespace Converter.Core;

public sealed record DialogControlInfo(string ControlType, string Name, string AutomationId, bool IsEnabled, bool IsPassword);

public enum DialogDecisionKind { Dismiss, Block }

public sealed record DialogDecision(DialogDecisionKind Kind, string Code, string Category, IReadOnlyList<string> PreferredButtons)
{
    internal static DialogDecision Dismiss(string category, params string[] preferredButtons) =>
        new(DialogDecisionKind.Dismiss, "", category, preferredButtons);
    internal static DialogDecision Block(string code) =>
        new(DialogDecisionKind.Block, code, "", Array.Empty<string>());
}

// Pure classification of an unexpected, positively owned Power BI Desktop window.
// Optional sign-in and informational dialogs may be dismissed ONLY when a positively
// identified signature matches (exact title/body/control markers and a present enabled
// decline control). Generic marketing/welcome/warning keywords never classify a dialog
// as dismissible. Credential/security, destructive/decision and error prompts and
// unknown, ambiguous or partially loaded dialogs always fail closed.
public static class DialogPolicy
{
    public const int MaxDismissalsPerFile = 12;

    static readonly string[] CredentialRisk =
    [
        "password", "credential", "passcode", "verify your identity", "authenticate", "authentication",
        "security key", "security code", "verification code", "two-factor", "two-step verification",
        "2-step verification", "password protected", "file is protected", "protected file", "protected view",
        "information protection", "sensitivity label", "encrypt", "windows security", "certificate",
        "trust center", "security warning"
    ];

    static readonly string[] DecisionRisk =
    [
        "overwrite", "replace", "delete", "discard", "permanently", "data loss", "lost data",
        "unsaved changes", "save changes", "do you want to save", "don't save", "dont save",
        "corrupt", "repair", "damaged", "can't open", "cannot open", "unable to open",
        "activation", "activate", "product key", "license", "subscription", "payment", "purchase",
        "buy now", "grant access", "allow access", "permission", "reset",
        "error", "failed", "failure", "went wrong", "not responding", "crash", "warning",
        "sign-in failed", "sign in failed", "can't sign in", "cannot sign in", "unable to sign in"
    ];

    // Signature 1: the observed optional Power BI Desktop email sign-in prompt.
    // Required: exact title, both observed purpose sentences, an email field and an
    // explicitly enabled decline button. Any missing/partial marker fails closed.
    static readonly string[] EmailSignInPurpose =
    [
        "power bi desktop and the power bi service work better together",
        "sign in to enhance your collaboration and access organizational content"
    ];

    // Signature 2: the observed Q&A retirement announcement.
    // Required: both announcement markers and its exact enabled Close Dialog button.
    static readonly string[] QnaAnnouncementMarkers =
    [
        "q&a visuals are going away",
        "q&a will be retired"
    ];

    static bool IsButton(DialogControlInfo c) =>
        c.ControlType.EndsWith("Button", StringComparison.OrdinalIgnoreCase);

    static bool IsEdit(DialogControlInfo c) =>
        c.ControlType.EndsWith("Edit", StringComparison.OrdinalIgnoreCase);

    static bool IsHyperlink(DialogControlInfo c) =>
        c.ControlType.EndsWith("Hyperlink", StringComparison.OrdinalIgnoreCase);

    static bool ContainsAny(string text, string[] phrases)
    {
        foreach (var phrase in phrases)
            if (text.Contains(phrase, StringComparison.Ordinal)) return true;
        return false;
    }

    static bool HasEnabledButton(IReadOnlyList<DialogControlInfo> controls, string normalizedName) =>
        controls.Any(c => c.IsEnabled && IsButton(c) &&
            (Normalize(c.Name) == normalizedName || Normalize(c.AutomationId) == normalizedName));

    static bool MatchesEmailSignIn(string titleText, IReadOnlyList<DialogControlInfo> controls)
    {
        // The observed prompt has this exact title after normalization.
        if (!string.Equals(titleText, "enter your email address", StringComparison.Ordinal)) return false;

        // Both purpose sentences must be present in non-hyperlink content.
        var textNames = controls.Where(c => !IsHyperlink(c))
            .Select(c => Normalize(c.Name)).Where(n => n.Length > 0).ToList();
        foreach (var marker in EmailSignInPurpose)
            if (!textNames.Any(n => n.Contains(marker, StringComparison.Ordinal))) return false;

        // The prompt must contain its enabled email input. A password input is never safe
        // and is rejected earlier by Classify; a disabled or absent email field is partial.
        var emailField = controls.Any(c => c.IsEnabled && IsEdit(c) &&
            (Normalize(c.Name).StartsWith("email", StringComparison.Ordinal) ||
             string.Equals(c.AutomationId, "i0116", StringComparison.Ordinal)));
        if (!emailField) return false;

        // An explicitly enabled decline control is mandatory; this also rejects
        // partially loaded dialogs that have content but no usable decline button yet.
        return HasEnabledButton(controls, "cancel") || HasEnabledButton(controls, "close");
    }

    static bool MatchesQnaAnnouncement(IReadOnlyList<DialogControlInfo> controls)
    {
        var names = controls.Select(c => Normalize(c.Name)).Where(n => n.Length > 0).ToList();
        if (!names.Any(n => n.Contains(QnaAnnouncementMarkers[0], StringComparison.Ordinal))) return false;
        if (!names.Any(n => n.Contains(QnaAnnouncementMarkers[1], StringComparison.Ordinal))) return false;
        // Only the exact observed Close Dialog button is approved for this announcement.
        return HasEnabledButton(controls, "close dialog");
    }

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = value.Replace('\u2019', '\'').Replace('\u2018', '\'')
            .Replace('\u201C', '"').Replace('\u201D', '"').Replace('\u00A0', ' ');
        var sb = new StringBuilder(text.Length);
        var space = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            // Strip menu accelerators such as "&Sign in" but keep literal ampersands such as "Q&A".
            if (ch == '&')
            {
                var prev = i > 0 ? text[i - 1] : ' ';
                var next = i + 1 < text.Length ? text[i + 1] : ' ';
                if (!char.IsLetterOrDigit(prev) || !char.IsLetterOrDigit(next)) continue;
            }
            if (char.IsWhiteSpace(ch)) { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString().TrimEnd(':', '.', '\u2026', ' ');
    }

    public static DialogDecision Classify(string? title, IReadOnlyList<DialogControlInfo> controls)
    {
        controls ??= Array.Empty<DialogControlInfo>();
        var titleText = Normalize(title);
        // Help hyperlinks such as "Forgot password?" are not credential prompts.
        var riskText = titleText + "\n" + string.Join("\n",
            controls.Where(c => !IsHyperlink(c)).Select(c => Normalize(c.Name)).Where(n => n.Length > 0));

        if (controls.Any(c => c.IsPassword)) return DialogDecision.Block("CREDENTIAL_PROMPT_BLOCKED");
        if (ContainsAny(riskText, CredentialRisk)) return DialogDecision.Block("CREDENTIAL_PROMPT_BLOCKED");
        if (ContainsAny(riskText, DecisionRisk)) return DialogDecision.Block("CONFIRMATION_PROMPT_BLOCKED");

        // Only positively identified optional dialogs are dismissible. A decision never
        // contains content actions (Sign in, Continue, Upgrade, Try, Buy, Remove Q&A, ...).
        if (MatchesEmailSignIn(titleText, controls))
            return DialogDecision.Dismiss("optional-sign-in", "cancel", "close");
        if (MatchesQnaAnnouncement(controls))
            return DialogDecision.Dismiss("informational", "close dialog");

        return DialogDecision.Block("UNEXPECTED_DESKTOP_DIALOG");
    }
}
