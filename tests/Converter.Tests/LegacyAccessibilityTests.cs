using Converter.Core;
using Converter.Windows;

namespace Converter.Tests;

internal static class LegacyAccessibilityTests
{
    const int RoleLink = 30;
    const int RoleText = 41;
    const int RoleEdit = 42;
    const int RoleButton = 43;
    const int StateUnavailable = 0x1;
    const int StateInvisible = 0x8000;
    const int StateProtected = 0x20000000;

    public static void Run(TestContext t)
    {
        // Complete legacy email dialog tree.
        var emailRoot = new FakeNode { Count = 6 };
        emailRoot.Kids.Add(t.Node("Microsoft Power BI Desktop", RoleText, 0));
        emailRoot.Kids.Add(t.Node(
            "Power BI Desktop and the Power BI service work better together. Sign in to enhance your collaboration and access organizational content.",
            RoleText, 0));
        emailRoot.Kids.Add(t.Node("Email:", RoleEdit, 0));
        emailRoot.Kids.Add(t.Node("Continue", RoleButton, 0));
        emailRoot.Kids.Add(t.Node("Cancel", RoleButton, 0));
        emailRoot.Kids.Add(t.Node("Close", RoleButton, 0));
        var emailTree = LegacyHtmlAccessibility.ReadTree(emailRoot);
        t.Assert(emailTree.Status == LegacyReadStatus.Complete && emailTree.Nodes.Count == 6,
            "complete MSAA tree read includes content and buttons");
        var emailControls = LegacyHtmlAccessibility.ToControls(emailTree.Nodes);
        var emailDecision = DialogPolicy.Classify("Enter your email address", emailControls);
        t.Assert(emailDecision.Kind == DialogDecisionKind.Dismiss && emailDecision.Category == "optional-sign-in",
            "legacy MSAA email prompt matches exact signature");
        var emailInvoke = LegacyHtmlAccessibility.InvokeFromTree(emailTree, emailDecision.PreferredButtons);
        t.Assert(emailInvoke == LegacyHtmlAccessibility.InvokeResult.Invoked && emailRoot.Invoked.SequenceEqual(new[] { 5 }),
            "MSAA invocation activates only the allow-listed Cancel control");

        // Legacy Q&A announcement tree.
        var qnaRoot = new FakeNode { Count = 4 };
        qnaRoot.Kids.Add(t.Node("Q&A visuals are going away", RoleText, 0));
        qnaRoot.Kids.Add(t.Node("Q&A will be retired in February 2027.", RoleText, 0));
        qnaRoot.Kids.Add(t.Node("Close Dialog", RoleButton, 0));
        qnaRoot.Kids.Add(t.Node("Remove Q&A visuals", RoleButton, 0));
        var qnaTree = LegacyHtmlAccessibility.ReadTree(qnaRoot);
        var qnaDecision = DialogPolicy.Classify("", LegacyHtmlAccessibility.ToControls(qnaTree.Nodes));
        t.Assert(qnaDecision.Kind == DialogDecisionKind.Dismiss &&
                 qnaDecision.PreferredButtons.SequenceEqual(new[] { "close dialog" }),
            "legacy MSAA Q&A tree matches announcement signature");
        var qnaInvoke = LegacyHtmlAccessibility.InvokeFromTree(qnaTree, qnaDecision.PreferredButtons);
        t.Assert(qnaInvoke == LegacyHtmlAccessibility.InvokeResult.Invoked && qnaRoot.Invoked.SequenceEqual(new[] { 3 }),
            "MSAA invocation activates exact Close Dialog and never Remove Q&A visuals");

        // Disabled Cancel skips to Close; hidden buttons are ineligible.
        var orderRoot = new FakeNode { Count = 3 };
        orderRoot.Kids.Add(t.Node("Cancel", RoleButton, StateUnavailable));
        orderRoot.Kids.Add(t.Node("Close", RoleButton, 0));
        orderRoot.Kids.Add(t.Node("Continue", RoleButton, 0));
        var orderTree = LegacyHtmlAccessibility.ReadTree(orderRoot);
        var orderControls = LegacyHtmlAccessibility.ToControls(orderTree.Nodes);
        t.Assert(!orderControls.Single(c => c.Name == "Cancel").IsEnabled,
            "unavailable MSAA state maps to disabled control");
        var orderInvoke = LegacyHtmlAccessibility.InvokeFromTree(orderTree, new[] { "cancel", "close" });
        t.Assert(orderInvoke == LegacyHtmlAccessibility.InvokeResult.Invoked && orderRoot.Invoked.SequenceEqual(new[] { 2 }),
            "disabled Cancel skips to enabled Close and never invokes Continue");

        var hiddenRoot = new FakeNode { Count = 2 };
        hiddenRoot.Kids.Add(t.Node("Cancel", RoleButton, StateInvisible));
        hiddenRoot.Kids.Add(t.Node("Message", RoleText, 0));
        var hiddenTree = LegacyHtmlAccessibility.ReadTree(hiddenRoot);
        var hiddenInvoke = LegacyHtmlAccessibility.InvokeFromTree(hiddenTree, new[] { "cancel" });
        t.Assert(hiddenInvoke == LegacyHtmlAccessibility.InvokeResult.NotFound && hiddenRoot.Invoked.Count == 0,
            "hidden MSAA button is not eligible for activation");

        // Ambiguous duplicates fail closed.
        var ambRoot = new FakeNode { Count = 2 };
        ambRoot.Kids.Add(t.Node("Cancel", RoleButton, 0));
        ambRoot.Kids.Add(t.Node("Cancel", RoleButton, 0));
        var ambTree = LegacyHtmlAccessibility.ReadTree(ambRoot);
        var ambInvoke = LegacyHtmlAccessibility.InvokeFromTree(ambTree, new[] { "cancel" });
        t.Assert(ambInvoke == LegacyHtmlAccessibility.InvokeResult.Ambiguous && ambRoot.Invoked.Count == 0,
            "duplicate matching MSAA controls fail closed without invocation");

        // Only allow-listed decline controls can ever be invoked.
        var contentRoot = new FakeNode { Count = 2 };
        contentRoot.Kids.Add(t.Node("Continue", RoleButton, 0));
        contentRoot.Kids.Add(t.Node("Remove Q&A visuals", RoleButton, 0));
        var contentTree = LegacyHtmlAccessibility.ReadTree(contentRoot);
        var contentInvoke = LegacyHtmlAccessibility.InvokeFromTree(contentTree, new[] { "cancel", "close", "close dialog" });
        t.Assert(contentInvoke == LegacyHtmlAccessibility.InvokeResult.NotFound && contentRoot.Invoked.Count == 0,
            "content actions are never invoked by the allow-list");

        // Protected/password state detection, including hidden protected nodes.
        var protRoot = new FakeNode { Count = 3 };
        protRoot.Kids.Add(t.Node("Sign in", RoleText, 0));
        protRoot.Kids.Add(t.Node("Password", RoleEdit, StateProtected | StateInvisible));
        protRoot.Kids.Add(t.Node("Cancel", RoleButton, 0));
        var protTree = LegacyHtmlAccessibility.ReadTree(protRoot);
        var protControls = LegacyHtmlAccessibility.ToControls(protTree.Nodes);
        t.Assert(protControls.Any(c => c.IsPassword), "protected MSAA node is marked as password even when hidden");
        var protDecision = DialogPolicy.Classify("Sign in", protControls);
        t.Assert(protDecision.Kind == DialogDecisionKind.Block && protDecision.Code == "CREDENTIAL_PROMPT_BLOCKED",
            "protected MSAA state blocks as credential prompt");
        var protInvoke = LegacyHtmlAccessibility.InvokeFromTree(protTree, new[] { "cancel" });
        t.Assert(protInvoke == LegacyHtmlAccessibility.InvokeResult.CredentialProtected && protRoot.Invoked.Count == 0,
            "MSAA actions are refused when any protected node is present");

        // Missing/failed MSAA information fails closed as incomplete.
        var noStateRoot = new FakeNode { Count = 2 };
        noStateRoot.Kids.Add(t.Node("Message", RoleText, 0));
        noStateRoot.Kids.Add(new LegacyAccessibleChild(true, "Cancel", RoleButton, null, null));
        var noStateTree = LegacyHtmlAccessibility.ReadTree(noStateRoot);
        t.Assert(noStateTree.Status == LegacyReadStatus.Incomplete, "missing MSAA state fails closed as incomplete");
        t.Assert(LegacyHtmlAccessibility.InvokeFromTree(noStateTree, new[] { "cancel" }) == LegacyHtmlAccessibility.InvokeResult.Incomplete &&
                 noStateRoot.Invoked.Count == 0,
            "incomplete MSAA tree refuses actions");

        var failedRoot = new FakeNode { Count = 1 };
        failedRoot.Kids.Add(new LegacyAccessibleChild(false, null, null, null, null));
        t.Assert(LegacyHtmlAccessibility.ReadTree(failedRoot).Status == LegacyReadStatus.Incomplete,
            "failed MSAA child read is incomplete");
        t.Assert(LegacyHtmlAccessibility.ReadTree(new FakeNode { Count = null }).Status == LegacyReadStatus.Incomplete,
            "unavailable MSAA child count is incomplete");

        // Nested node action targets its own parent.
        var nested = new FakeNode { Count = 1 };
        nested.Kids.Add(t.Node("Cancel", RoleButton, 0));
        var nestRoot = new FakeNode { Count = 1 };
        nestRoot.Kids.Add(new LegacyAccessibleChild(true, "Group", RoleText, 0, nested));
        var nestTree = LegacyHtmlAccessibility.ReadTree(nestRoot);
        t.Assert(nestTree.Status == LegacyReadStatus.Complete && nestTree.Nodes.Count == 2,
            "nested MSAA tree is traversed");
        var nestInvoke = LegacyHtmlAccessibility.InvokeFromTree(nestTree, new[] { "cancel" });
        t.Assert(nestInvoke == LegacyHtmlAccessibility.InvokeResult.Invoked &&
                 nested.Invoked.SequenceEqual(new[] { 1 }) && nestRoot.Invoked.Count == 0,
            "MSAA action is invoked on the control's parent node");

        // Excessively deep tree fails closed.
        var deepRoot = new FakeNode { Count = 1 };
        var cursor = deepRoot;
        for (var i = 0; i < 12; i++)
        {
            var next = new FakeNode { Count = 1 };
            cursor.Kids.Add(new LegacyAccessibleChild(true, "Level", RoleText, 0, next));
            cursor = next;
        }
        cursor.Count = 0;
        var deepTree = LegacyHtmlAccessibility.ReadTree(deepRoot);
        t.Assert(deepTree.Status == LegacyReadStatus.Incomplete &&
                 LegacyHtmlAccessibility.InvokeFromTree(deepTree, new[] { "cancel" }) == LegacyHtmlAccessibility.InvokeResult.Incomplete &&
                 deepRoot.Invoked.Count == 0,
            "excessively deep MSAA tree fails closed without actions");

        // Role mapping.
        var rolesRoot = new FakeNode { Count = 4 };
        rolesRoot.Kids.Add(t.Node("A", RoleLink, 0));
        rolesRoot.Kids.Add(t.Node("B", RoleEdit, 0));
        rolesRoot.Kids.Add(t.Node("C", RoleButton, 0));
        rolesRoot.Kids.Add(t.Node("D", RoleText, 0));
        var roles = LegacyHtmlAccessibility.ToControls(LegacyHtmlAccessibility.ReadTree(rolesRoot).Nodes);
        t.Assert(roles[0].ControlType == "ControlType.Hyperlink" && roles[1].ControlType == "ControlType.Edit" &&
                 roles[2].ControlType == "ControlType.Button" && roles[3].ControlType == "ControlType.Text",
            "MSAA roles map to dialog control types");

        // Unavailable interop boundaries.
        t.Assert(LegacyHtmlAccessibility.BlockCode(LegacyReadStatus.Unavailable) == "LEGACY_ACCESSIBILITY_UNAVAILABLE" &&
                 LegacyHtmlAccessibility.BlockCode(LegacyReadStatus.Incomplete) == "LEGACY_ACCESSIBILITY_INCOMPLETE" &&
                 LegacyHtmlAccessibility.BlockCode(LegacyReadStatus.Complete) == null &&
                 LegacyHtmlAccessibility.BlockCode(LegacyReadStatus.NoLegacyHost) == null,
            "legacy accessibility block codes map fail-closed states");
        t.Assert(LegacyHtmlAccessibility.ReadDialog(IntPtr.Zero).Status == LegacyReadStatus.Unavailable,
            "ReadDialog rejects zero handle as unavailable");
        t.Assert(LegacyHtmlAccessibility.InvokeDismissButton(IntPtr.Zero, new[] { "cancel" }) == LegacyHtmlAccessibility.InvokeResult.Unavailable,
            "InvokeDismissButton rejects zero handle as unavailable");
        t.Assert(LegacyHtmlAccessibility.InvokeDismissButton(IntPtr.Zero, new[] { "cancel" }) == LegacyHtmlAccessibility.InvokeResult.Unavailable,
            "missing MSAA client boundary fails closed as unavailable");
    }
}
