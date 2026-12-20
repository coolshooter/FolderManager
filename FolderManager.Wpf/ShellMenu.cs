using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FolderManager.Wpf;

/// <summary>
/// Hosts the Windows shell's context menu for native files and folders.
/// </summary>
internal static class ShellMenu
{
    private const uint AppCommand = 0x7FFF;
    private const string ShellLibrary = "shell32.dll";
    private const string UserLibrary = "user32.dll";

    /// <summary>
    /// Shows the shell menu, with one entry for app-specific commands. Returns false if unavailable.
    /// </summary>
    internal static bool Show(Window owner, string[] paths, Action appCommands, Action refreshed)
    {
        var absolute = new nint[paths.Length];
        var children = new nint[paths.Length];
        IShellFolder? folder = null;
        IContextMenu? menu = null;
        var window = new WindowInteropHelper(owner).Handle;
        try
        {
            for (int index = 0; index < paths.Length; index++)
            {
                Marshal.ThrowExceptionForHR(SHParseDisplayName(paths[index], 0, out absolute[index], 0, out _));
                if (index == 0)
                {
                    var folderId = typeof(IShellFolder).GUID;
                    Marshal.ThrowExceptionForHR(SHBindToParent(absolute[index], ref folderId, out folder, out children[index]));
                }
                else
                {
                    children[index] = ILFindLastID(absolute[index]);
                }
            }

            var menuId = typeof(IContextMenu).GUID;
            Marshal.ThrowExceptionForHR(folder!.GetUIObjectOf(window, (uint)children.Length, children,
                ref menuId, 0, out menu));
            return ShowContextMenu(window, menu, appCommands, refreshed);
        }
        catch (COMException)
        {
            return false;
        }
        finally
        {
            if (menu is not null) Marshal.ReleaseComObject(menu);
            if (folder is not null) Marshal.ReleaseComObject(folder);
            foreach (var item in absolute) Marshal.FreeCoTaskMem(item);
        }
    }

    /// <summary>
    /// Shows the Windows shell background menu for the current physical folder, with one entry for
    /// Folder Manager commands. Returns false if unavailable.
    /// </summary>
    internal static bool ShowFolderBackground(Window owner, string folderPath, Action appCommands,
        Action refreshed)
    {
        nint absolute = 0;
        IShellFolder? folder = null;
        IContextMenu? menu = null;
        var window = new WindowInteropHelper(owner).Handle;
        try
        {
            Marshal.ThrowExceptionForHR(SHParseDisplayName(folderPath, 0, out absolute, 0, out _));
            var folderId = typeof(IShellFolder).GUID;
            Marshal.ThrowExceptionForHR(SHBindToObject(0, absolute, 0, ref folderId, out folder));
            var menuId = typeof(IContextMenu).GUID;
            Marshal.ThrowExceptionForHR(folder.CreateViewObject(window, ref menuId, out menu));
            return ShowContextMenu(window, menu, appCommands, refreshed);
        }
        catch (COMException)
        {
            return false;
        }
        finally
        {
            if (menu is not null) Marshal.ReleaseComObject(menu);
            if (folder is not null) Marshal.ReleaseComObject(folder);
            if (absolute != 0) Marshal.FreeCoTaskMem(absolute);
        }
    }

    private static bool ShowContextMenu(nint window, IContextMenu menu, Action appCommands, Action refreshed)
    {
        nint popup = 0;
        try
        {
            popup = CreatePopupMenu();
            Marshal.ThrowExceptionForHR(menu.QueryContextMenu(popup, 0, 1, AppCommand - 1, 0));
            AppendMenu(popup, 0x800, 0, null);
            AppendMenu(popup, 0, AppCommand, "Folder Manager commands…");
            GetCursorPos(out var point);
            var source = HwndSource.FromHwnd(window);
            HwndSourceHook? hook = null;
            if (menu is IContextMenu3 menu3 && source is not null)
            {
                hook = (nint handle, int message, nint wParam, nint lParam, ref bool handled) =>
                {
                    if (message is 0x0117 or 0x002B or 0x002C or 0x0120 &&
                        menu3.HandleMenuMsg2((uint)message, wParam, lParam, out var result) == 0)
                    {
                        handled = true;
                        return result;
                    }

                    return 0;
                };
                source.AddHook(hook);
            }

            uint choice;
            try
            {
                choice = TrackPopupMenuEx(popup, 0x0102, point.X, point.Y, window, 0);
            }
            finally
            {
                if (hook is not null) source!.RemoveHook(hook);
            }

            if (choice == AppCommand)
            {
                appCommands();
            }
            else if (choice != 0)
            {
                var command = new InvokeCommand
                {
                    Size = Marshal.SizeOf<InvokeCommand>(), Window = window, Verb = (nint)(choice - 1), Show = 1
                };
                Marshal.ThrowExceptionForHR(menu.InvokeCommand(ref command));
                refreshed();
            }

            return true;
        }
        finally
        {
            if (popup != 0) DestroyMenu(popup);
        }
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        void ParseDisplayName();
        void EnumObjects();
        void BindToObject();
        void BindToStorage();
        void CompareIDs();
        [PreserveSig] int CreateViewObject(nint owner, ref Guid id,
            [MarshalAs(UnmanagedType.Interface)] out IContextMenu menu);
        void GetAttributesOf();
        [PreserveSig] int GetUIObjectOf(nint owner, uint count,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] nint[] children,
            ref Guid id, nint reserved, [MarshalAs(UnmanagedType.Interface)] out IContextMenu menu);
    }

    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(nint menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeCommand info);
        void GetCommandString();
    }

    [ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        void QueryContextMenu();
        void InvokeCommand();
        void GetCommandString();
        void HandleMenuMsg();
        [PreserveSig] int HandleMenuMsg2(uint message, nint wParam, nint lParam, out nint result);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InvokeCommand
    {
        public int Size;
        public int Mask;
        public nint Window;
        public nint Verb;
        public nint Parameters;
        public nint Directory;
        public int Show;
        public int HotKey;
        public nint Icon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X; public int Y; }

    [DllImport(ShellLibrary, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHParseDisplayName(string path, nint context, out nint id, uint mask, out uint attributes);
    [DllImport(ShellLibrary)]
    private static extern int SHBindToParent(nint id, ref Guid iid, out IShellFolder folder, out nint child);
    [DllImport(ShellLibrary)]
    private static extern int SHBindToObject(nint shellFolder, nint id, nint bindContext,
        ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellFolder folder);
    [DllImport(ShellLibrary)]
    private static extern nint ILFindLastID(nint id);
    [DllImport(UserLibrary)]
    private static extern nint CreatePopupMenu();
    [DllImport(UserLibrary, CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? text);
    [DllImport(UserLibrary)]
    private static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint options);
    [DllImport(UserLibrary)]
    private static extern bool DestroyMenu(nint menu);
    [DllImport(UserLibrary)]
    private static extern bool GetCursorPos(out CursorPoint point);
}
