using Converter.Core;

namespace Converter.Tests;

internal static class DialogPolicyTests
{
    public static void Run(TestContext t)
    {
        static DialogControlInfo C(string type, string name, string id = "", bool enabled = true, bool password = false) =>
            new(type, name, id, enabled, password);
        const string purpose1 = "Power BI Desktop and the Power BI service work better together.";
        const string purpose2 = "Sign in to enhance your collaboration and access organizational content.";

        // Positively identified optional email sign-in prompt.
        var signIn = DialogPolicy.Classify("Enter your email address",
        [
            C("ControlType.Text", purpose1),
            C("ControlType.Text", purpose2),
            C("ControlType.Edit", "Email", "i0116"),
            C("ControlType.Hyperlink", "Forgot password?"),
            C("ControlType.Button", "Continue"),
            C("ControlType.Button", "Cancel"),
            C("ControlType.Button", "Close", "Close")
        ]);
        t.Assert(signIn.Kind == DialogDecisionKind.Dismiss && signIn.Category == "optional-sign-in" &&
                 signIn.PreferredButtons.SequenceEqual(new[] { "cancel", "close" }),
            "exact email sign-in signature dismisses via Cancel/Close only, never Continue");
        var signInAlt = DialogPolicy.Classify("Enter your email address",
        [
            C("ControlType.Text", purpose1),
            C("ControlType.Text", purpose2),
            C("ControlType.Edit", "Email, phone, or Skype", "i0116"),
            C("ControlType.Button", "Cancel")
        ]);
        t.Assert(signInAlt.Kind == DialogDecisionKind.Dismiss && signInAlt.Category == "optional-sign-in",
            "email sign-in signature matches observed AutomationId variant");

        // Partial/ambiguous email prompts fail closed.
        var wrongTitle = DialogPolicy.Classify("Sign in",
        [
            C("ControlType.Text", purpose1), C("ControlType.Text", purpose2),
            C("ControlType.Edit", "Email", "i0116"), C("ControlType.Button", "Cancel")
        ]);
        t.Assert(wrongTitle.Kind == DialogDecisionKind.Block && wrongTitle.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "email prompt with wrong title fails closed");
        var partialSentence = DialogPolicy.Classify("Enter your email address",
        [
            C("ControlType.Text", purpose1), C("ControlType.Edit", "Email", "i0116"),
            C("ControlType.Button", "Cancel")
        ]);
        t.Assert(partialSentence.Kind == DialogDecisionKind.Block && partialSentence.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "partially loaded email prompt missing purpose sentence fails closed");
        var noDecline = DialogPolicy.Classify("Enter your email address",
        [
            C("ControlType.Text", purpose1), C("ControlType.Text", purpose2),
            C("ControlType.Edit", "Email", "i0116"), C("ControlType.Button", "Continue")
        ]);
        t.Assert(noDecline.Kind == DialogDecisionKind.Block && noDecline.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "email prompt without approved decline control fails closed");
        var disabledDecline = DialogPolicy.Classify("Enter your email address",
        [
            C("ControlType.Text", purpose1), C("ControlType.Text", purpose2),
            C("ControlType.Edit", "Email", "i0116"), C("ControlType.Button", "Cancel", enabled: false)
        ]);
        t.Assert(disabledDecline.Kind == DialogDecisionKind.Block && disabledDecline.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "email prompt with disabled decline control fails closed");
        var noEmailField = DialogPolicy.Classify("Enter your email address",
        [
            C("ControlType.Text", purpose1), C("ControlType.Text", purpose2),
            C("ControlType.Button", "Cancel")
        ]);
        t.Assert(noEmailField.Kind == DialogDecisionKind.Block && noEmailField.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "email prompt without enabled email field fails closed");
        var disabledEmail = DialogPolicy.Classify("Enter your email address",
        [
            C("ControlType.Text", purpose1), C("ControlType.Text", purpose2),
            C("ControlType.Edit", "Email", "i0116", enabled: false), C("ControlType.Button", "Cancel")
        ]);
        t.Assert(disabledEmail.Kind == DialogDecisionKind.Block && disabledEmail.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "email prompt with disabled email field fails closed");
        var emailPassword = DialogPolicy.Classify("Enter your email address",
        [
            C("ControlType.Text", purpose1), C("ControlType.Text", purpose2),
            C("ControlType.Edit", "Email", "i0116"), C("ControlType.Edit", "Password", "i0118", password: true),
            C("ControlType.Button", "Cancel")
        ]);
        t.Assert(emailPassword.Kind == DialogDecisionKind.Block && emailPassword.Code == "CREDENTIAL_PROMPT_BLOCKED",
            "email prompt containing a password field blocks as credential prompt");
        var titledWarning = DialogPolicy.Classify("Enter your email address - Warning",
        [
            C("ControlType.Text", purpose1), C("ControlType.Text", purpose2),
            C("ControlType.Edit", "Email", "i0116"), C("ControlType.Button", "Cancel")
        ]);
        t.Assert(titledWarning.Kind == DialogDecisionKind.Block && titledWarning.Code == "CONFIRMATION_PROMPT_BLOCKED",
            "risk wording in title blocks even an otherwise matching signature");

        // Legacy MSAA shape.
        var legacyEmail = DialogPolicy.Classify("Enter your email address",
        [
            C("ControlType.Edit", "Microsoft Power BI Desktop"),
            C("ControlType.Edit", purpose1 + " " + purpose2),
            C("ControlType.Edit", "Email:"),
            C("ControlType.Button", "Continue"),
            C("ControlType.Button", "Cancel"),
            C("ControlType.Button", "Close")
        ]);
        t.Assert(legacyEmail.Kind == DialogDecisionKind.Dismiss && legacyEmail.Category == "optional-sign-in" &&
                 legacyEmail.PreferredButtons.Contains("cancel") && !legacyEmail.PreferredButtons.Contains("continue"),
            "legacy MSAA email prompt dismissed without Continue");

        // Positively identified Q&A announcement.
        var qna = DialogPolicy.Classify("",
        [
            C("ControlType.Group", "Q&A visuals are going away", "mat-mdc-dialog-0"),
            C("ControlType.Text", "Q&A visuals are going away", "mat-mdc-dialog-title-0"),
            C("ControlType.Button", "Close Dialog", "closeButton"),
            C("ControlType.Text", "Q&A will be retired in February 2027. Use Copilot to chat with your data and get richer answers."),
            C("ControlType.Hyperlink", "Learn more about Copilot"),
            C("ControlType.Hyperlink", "Q&A Retirement Announcement"),
            C("ControlType.Button", "Remove Q&A visuals", "okButton")
        ]);
        t.Assert(qna.Kind == DialogDecisionKind.Dismiss && qna.Category == "informational" &&
                 qna.PreferredButtons.SequenceEqual(new[] { "close dialog" }),
            "exact Q&A announcement dismisses only via Close Dialog, not Remove Q&A visuals");
        var qnaPartial = DialogPolicy.Classify("",
        [
            C("ControlType.Text", "Q&A visuals are going away"),
            C("ControlType.Button", "Close Dialog", "closeButton")
        ]);
        t.Assert(qnaPartial.Kind == DialogDecisionKind.Block && qnaPartial.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "partial Q&A announcement fails closed");
        var qnaDisabled = DialogPolicy.Classify("",
        [
            C("ControlType.Text", "Q&A visuals are going away"),
            C("ControlType.Text", "Q&A will be retired in February 2027."),
            C("ControlType.Button", "Close Dialog", "closeButton", enabled: false)
        ]);
        t.Assert(qnaDisabled.Kind == DialogDecisionKind.Block && qnaDisabled.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "Q&A announcement with disabled Close Dialog fails closed");
        var qnaGenericClose = DialogPolicy.Classify("",
        [
            C("ControlType.Text", "Q&A visuals are going away"),
            C("ControlType.Text", "Q&A will be retired in February 2027."),
            C("ControlType.Button", "Close")
        ]);
        t.Assert(qnaGenericClose.Kind == DialogDecisionKind.Block && qnaGenericClose.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "Q&A announcement without exact Close Dialog fails closed");

        // Generic marketing/welcome/trial/unknown dialogs are blocked, not dismissed by keywords.
        var whatsNew = DialogPolicy.Classify("What's new in Power BI Desktop",
        [
            C("ControlType.Text", "New features are available"),
            C("ControlType.Button", "Close", "Close"),
            C("ControlType.Button", "Learn more")
        ]);
        t.Assert(whatsNew.Kind == DialogDecisionKind.Block && whatsNew.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "generic What's new dialog blocks without a positive signature");
        var trial = DialogPolicy.Classify("Try Power BI Pro",
        [
            C("ControlType.Button", "Upgrade"),
            C("ControlType.Button", "No thanks")
        ]);
        t.Assert(trial.Kind == DialogDecisionKind.Block && trial.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "trial/marketing dialog blocks without a positive signature");
        var welcome = DialogPolicy.Classify("Welcome to Power BI",
        [
            C("ControlType.Text", "Get started with Power BI"),
            C("ControlType.Button", "Close", "Close"),
            C("ControlType.Button", "Get started")
        ]);
        t.Assert(welcome.Kind == DialogDecisionKind.Block && welcome.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "welcome dialog blocks without a positive signature");
        var feedback = DialogPolicy.Classify("Send feedback",
        [
            C("ControlType.Button", "Send feedback"),
            C("ControlType.Button", "Close", "Close")
        ]);
        t.Assert(feedback.Kind == DialogDecisionKind.Block && feedback.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "feedback dialog blocks without a positive signature");
        var unknown = DialogPolicy.Classify("Contoso Prompt",
        [
            C("ControlType.Text", "Choose an option to continue"),
            C("ControlType.Button", "Continue")
        ]);
        t.Assert(unknown.Kind == DialogDecisionKind.Block && unknown.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "unknown desktop dialog blocks");
        var helpLink = DialogPolicy.Classify("Need help?",
        [
            C("ControlType.Hyperlink", "Forgot password?")
        ]);
        t.Assert(helpLink.Kind == DialogDecisionKind.Block && helpLink.Code == "UNEXPECTED_DESKTOP_DIALOG",
            "help hyperlink is not treated as credential prompt and generic dialog still blocks");

        // Credential and decision/risk prompts always block, regardless of decline buttons.
        var password = DialogPolicy.Classify("Sign in",
        [
            C("ControlType.Edit", "Password", "i0118", password: true),
            C("ControlType.Button", "Close", "Close")
        ]);
        t.Assert(password.Kind == DialogDecisionKind.Block && password.Code == "CREDENTIAL_PROMPT_BLOCKED",
            "password field blocks");
        var protectedFile = DialogPolicy.Classify("Power BI Desktop",
        [
            C("ControlType.Text", "This file is password protected. Enter the password to open it."),
            C("ControlType.Button", "Close", "Close")
        ]);
        t.Assert(protectedFile.Kind == DialogDecisionKind.Block && protectedFile.Code == "CREDENTIAL_PROMPT_BLOCKED",
            "protected file prompt blocks");
        var securityWarning = DialogPolicy.Classify("Security Warning",
        [
            C("ControlType.Text", "Do you want to run this file?"),
            C("ControlType.Button", "Yes"),
            C("ControlType.Button", "No")
        ]);
        t.Assert(securityWarning.Kind == DialogDecisionKind.Block && securityWarning.Code == "CREDENTIAL_PROMPT_BLOCKED",
            "security warning prompt blocks");
        var replace = DialogPolicy.Classify("Confirm Save As",
        [
            C("ControlType.Text", "Do you want to replace the existing file?"),
            C("ControlType.Button", "Yes"),
            C("ControlType.Button", "No")
        ]);
        t.Assert(replace.Kind == DialogDecisionKind.Block && replace.Code == "CONFIRMATION_PROMPT_BLOCKED",
            "overwrite/replace confirmation blocks");
        var unsaved = DialogPolicy.Classify("Microsoft Power BI Desktop",
        [
            C("ControlType.Text", "Do you want to save your changes?"),
            C("ControlType.Button", "Save"),
            C("ControlType.Button", "Don't save"),
            C("ControlType.Button", "Cancel")
        ]);
        t.Assert(unsaved.Kind == DialogDecisionKind.Block && unsaved.Code == "CONFIRMATION_PROMPT_BLOCKED",
            "unsaved-changes prompt blocks even with Cancel");
        var errorDialog = DialogPolicy.Classify("Something went wrong",
        [
            C("ControlType.Text", "We couldn't complete the operation"),
            C("ControlType.Button", "Close", "Close")
        ]);
        t.Assert(errorDialog.Kind == DialogDecisionKind.Block && errorDialog.Code == "CONFIRMATION_PROMPT_BLOCKED",
            "error prompt blocks");
        var signInFailed = DialogPolicy.Classify("Sign in failed",
        [
            C("ControlType.Text", "Please try again"),
            C("ControlType.Button", "Close", "Close")
        ]);
        t.Assert(signInFailed.Kind == DialogDecisionKind.Block && signInFailed.Code == "CONFIRMATION_PROMPT_BLOCKED",
            "sign-in failed prompt blocks");

        // Normalization.
        t.Assert(DialogPolicy.Normalize("Q&A") == "q&a", "normalization keeps literal Q&A ampersand");
        t.Assert(DialogPolicy.Normalize("&Sign in") == "sign in", "normalization strips menu accelerator");
        t.Assert(DialogPolicy.Normalize("Close Dialog") == "close dialog", "normalization lowercases control name");
        t.Assert(DialogPolicy.Normalize("Q&A Will Be Retired\u2026") == "q&a will be retired", "normalization trims trailing ellipsis");
        t.Assert(DialogPolicy.Normalize("Don\u2019t \u201Cnow\u201D\u00A0x") == "don't \"now\" x", "normalization folds quotes and non-breaking space");
        t.Assert(DialogPolicy.Normalize(null) == "" && DialogPolicy.Normalize("   ") == "", "normalization handles empty/null");
    }
}
