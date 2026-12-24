using System.Runtime.InteropServices;
using System.Text;
using Converter.Core;

namespace Converter.Windows;

public enum LegacyReadStatus { NoLegacyHost, Complete, Unavailable, Incomplete }

public sealed record LegacyDialogRead(LegacyReadStatus Status, IReadOnlyList<DialogControlInfo> Controls);

internal sealed record LegacyAccessibleChild(bool Complete, string? Name, int? Role, int? State, ILegacyAccessibleNode? Nested);

internal interface ILegacyAccessibleNode
{
    int? ChildCount { get; }
    LegacyAccessibleChild ReadChild(int childId);
    bool Invoke(int childId);
}

internal sealed record LegacyNodeSnapshot(string Name, int Role, int State, ILegacyAccessibleNode Parent, int ChildId);
internal sealed record LegacyTreeRead(LegacyReadStatus Status, IReadOnlyList<LegacyNodeSnapshot> Nodes);

// Reads legacy HTML dialogs hosted by Power BI Desktop in Internet Explorer_Server.
// UIA exposes only unnamed panes for these dialogs; MSAA exposes the text and push buttons.
// Only standard MSAA client calls are used, scoped to a positively owned top-level dialog.
// Password/protected state is detected explicitly; unavailable state or any incomplete
// traversal fails closed. Actions are limited to an exact allow-listed decline button.
internal static class LegacyHtmlAccessibility
{
    const uint OBJID_CLIENT = 0xFFFFFFFC;
    const int StateUnavailable = 0x1;
    const int StateInvisible = 0x8000;
    const int StateOffscreen = 0x10000;
    const int StateProtected = 0x20000000;
    const int RolePushButton = 43;
    const int RoleLink = 30;
    const int RoleEditableText = 42;
    const int MaxDepth = 8;
    const int MaxNodes = 400;
    static readonly Guid IID_IAccessible = new("618736e0-3c3d-11cf-810c-00aa00389b71");

    [ComImport]
    [Guid("618736e0-3c3d-11cf-810c-00aa00389b71")]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    interface IAccessibleMsaa
    {
        [DispId(-5001)]
        int accChildCount { get; }
        [DispId(-5002)]
        object? get_accChild([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
        [DispId(-5003)]
        string? get_accName([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
        [DispId(-5006)]
        object? get_accRole([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
        [DispId(-5007)]
        object? get_accState([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
        [DispId(-5013)]
        string? get_accDefaultAction([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
        [DispId(-5018)]
        void accDoDefaultAction([In, Optional, MarshalAs(UnmanagedType.Struct)] object varChild);
    }

    [DllImport("oleacc.dll")]
    static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint objectId, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessibleMsaa? accessible);

    [DllImport("user32.dll")]
    static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);

    delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

    internal enum InvokeResult
    {
        NotFound,
        Ambiguous,
        Invoked,
        Failed,
        Incomplete,
        Unavailable,
        CredentialProtected
    }

    sealed class MsaaNode(IAccessibleMsaa accessible) : ILegacyAccessibleNode
    {
        public int? ChildCount
        {
            get
            {
                try { return accessible.accChildCount; }
                catch (Exception e) when (InteropFailure(e)) { return null; }
            }
        }

        public LegacyAccessibleChild ReadChild(int childId)
        {
            try
            {
                var name = accessible.get_accName(childId);
                var roleValue = accessible.get_accRole(childId);
                var stateValue = accessible.get_accState(childId);
                var roleOk = TryVariantInt(roleValue, out var role);
                var stateOk = TryVariantInt(stateValue, out var state);
                var nestedOk = true;
                ILegacyAccessibleNode? nested = null;
                var child = accessible.get_accChild(childId);
                if (child != null)
                {
                    if (child is IAccessibleMsaa nestedAccessible) nested = new MsaaNode(nestedAccessible);
                    else if (child is not int) nestedOk = false;
                }
                return new LegacyAccessibleChild(roleOk && stateOk && nestedOk, name,
                    roleOk ? role : null, stateOk ? state : null, nested);
            }
            catch (Exception e) when (InteropFailure(e))
            {
                return new LegacyAccessibleChild(false, null, null, null, null);
            }
        }

        public bool Invoke(int childId)
        {
            try { accessible.accDoDefaultAction(childId); return true; }
            catch (Exception e) when (InteropFailure(e)) { return false; }
        }
    }

    static IntPtr[] FindInternetExplorerServers(IntPtr top)
    {
        var found = new List<IntPtr>();
        EnumProc callback = (hwnd, _) =>
        {
            var name = new StringBuilder(64);
            if (GetClassName(hwnd, name, name.Capacity) > 0 &&
                string.Equals(name.ToString(), "Internet Explorer_Server", StringComparison.Ordinal))
            {
                found.Add(hwnd);
            }
            return true;
        };
        EnumChildWindows(top, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return found.ToArray();
    }

    static IAccessibleMsaa? Client(IntPtr server)
    {
        var iid = IID_IAccessible;
        try
        {
            return AccessibleObjectFromWindow(server, OBJID_CLIENT, ref iid, out var accessible) == 0
                ? accessible
                : null;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    static bool TryVariantInt(object? value, out int result)
    {
        result = 0;
        try
        {
            switch (value)
            {
                case null: return false;
                case int i: result = i; return true;
                case short s: result = s; return true;
                case ushort us: result = us; return true;
                case uint ui: result = unchecked((int)ui); return true;
                case long l when l is >= int.MinValue and <= int.MaxValue: result = (int)l; return true;
                case long: return false;
                default:
                    result = Convert.ToInt32(value);
                    return true;
            }
        }
        catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException or COMException)
        {
            return false;
        }
    }

    static string RoleName(int role) => role switch
    {
        RolePushButton => "ControlType.Button",
        RoleEditableText => "ControlType.Edit",
        RoleLink => "ControlType.Hyperlink",
        _ => "ControlType.Text"
    };

    static bool InteropFailure(Exception e) =>
        e is COMException or InvalidCastException or NotImplementedException or ArgumentException or
            InvalidOperationException or OverflowException or UnauthorizedAccessException;

    static void Walk(ILegacyAccessibleNode parent, int depth, ref int remaining,
        List<LegacyNodeSnapshot> nodes, ref bool complete)
    {
        if (depth > MaxDepth) { complete = false; return; }
        var count = parent.ChildCount;
        if (count == null || count.Value < 0) { complete = false; return; }
        for (var i = 1; i <= count.Value; i++)
        {
            if (remaining <= 0) { complete = false; return; }
            remaining--;
            var child = parent.ReadChild(i);
            if (!child.Complete || child.Role is null || child.State is null)
            {
                complete = false;
                continue;
            }
            nodes.Add(new LegacyNodeSnapshot(child.Name ?? "", child.Role.Value, child.State.Value, parent, i));
            if (child.Nested != null) Walk(child.Nested, depth + 1, ref remaining, nodes, ref complete);
        }
    }

    internal static LegacyTreeRead ReadTree(ILegacyAccessibleNode? root)
    {
        if (root == null) return new LegacyTreeRead(LegacyReadStatus.Unavailable, []);
        var nodes = new List<LegacyNodeSnapshot>();
        var complete = true;
        var remaining = MaxNodes;
        Walk(root, 0, ref remaining, nodes, ref complete);
        return new LegacyTreeRead(complete ? LegacyReadStatus.Complete : LegacyReadStatus.Incomplete, nodes);
    }

    static bool Visible(int state) => (state & (StateInvisible | StateOffscreen)) == 0;
    static bool Enabled(int state) => (state & StateUnavailable) == 0;
    static bool Protected(int state) => (state & StateProtected) != 0;

    internal static IReadOnlyList<DialogControlInfo> ToControls(IReadOnlyList<LegacyNodeSnapshot> nodes)
    {
        var controls = new List<DialogControlInfo>(nodes.Count);
        foreach (var node in nodes)
        {
            var enabled = Enabled(node.State);
            var password = Protected(node.State);
            if (password)
            {
                // Protected nodes fail closed even if hidden/offscreen.
                controls.Add(new DialogControlInfo(RoleName(node.Role), node.Name, "", enabled, true));
                continue;
            }
            if (Visible(node.State) && (!string.IsNullOrWhiteSpace(node.Name) || node.Role == RolePushButton))
                controls.Add(new DialogControlInfo(RoleName(node.Role), node.Name, "", enabled, false));
        }
        return controls;
    }

    static LegacyTreeRead ReadTreeForClient(IAccessibleMsaa? client) =>
        client == null ? new LegacyTreeRead(LegacyReadStatus.Unavailable, []) : ReadTree(new MsaaNode(client));

    public static LegacyDialogRead ReadDialog(IntPtr dialogHandle)
    {
        if (dialogHandle == IntPtr.Zero) return new LegacyDialogRead(LegacyReadStatus.Unavailable, []);
        var servers = FindInternetExplorerServers(dialogHandle);
        if (servers.Length == 0) return new LegacyDialogRead(LegacyReadStatus.NoLegacyHost, []);
        if (servers.Length > 1) return new LegacyDialogRead(LegacyReadStatus.Incomplete, []);
        var tree = ReadTreeForClient(Client(servers[0]));
        if (tree.Status != LegacyReadStatus.Complete)
            return new LegacyDialogRead(tree.Status, []);
        return new LegacyDialogRead(LegacyReadStatus.Complete, ToControls(tree.Nodes));
    }

    internal static string? BlockCode(LegacyReadStatus status) => status switch
    {
        LegacyReadStatus.Unavailable => "LEGACY_ACCESSIBILITY_UNAVAILABLE",
        LegacyReadStatus.Incomplete => "LEGACY_ACCESSIBILITY_INCOMPLETE",
        _ => null
    };

    internal static InvokeResult InvokeFromTree(LegacyTreeRead tree, IReadOnlyList<string> preferred)
    {
        if (tree.Status == LegacyReadStatus.Unavailable) return InvokeResult.Unavailable;
        if (tree.Status != LegacyReadStatus.Complete) return InvokeResult.Incomplete;
        if (tree.Nodes.Any(n => Protected(n.State))) return InvokeResult.CredentialProtected;
        foreach (var wanted in preferred)
        {
            var matches = tree.Nodes.Where(n =>
                n.Role == RolePushButton && Visible(n.State) && Enabled(n.State) &&
                string.Equals(DialogPolicy.Normalize(n.Name), wanted, StringComparison.Ordinal)).ToList();
            if (matches.Count > 1) return InvokeResult.Ambiguous;
            if (matches.Count == 0) continue;
            var match = matches[0];
            return match.Parent.Invoke(match.ChildId) ? InvokeResult.Invoked : InvokeResult.Failed;
        }
        return InvokeResult.NotFound;
    }

    public static InvokeResult InvokeDismissButton(IntPtr dialogHandle, IReadOnlyList<string> preferred)
    {
        if (dialogHandle == IntPtr.Zero) return InvokeResult.Unavailable;
        var servers = FindInternetExplorerServers(dialogHandle);
        if (servers.Length == 0) return InvokeResult.NotFound;
        if (servers.Length > 1) return InvokeResult.Incomplete;
        var tree = ReadTreeForClient(Client(servers[0]));
        return InvokeFromTree(tree, preferred);
    }
}
