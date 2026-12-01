using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DailyPlanner;

/// <summary>Keeps our top-level window in the desktop's window group, without changing Explorer's windows.</summary>
internal sealed class DesktopLayer : IDisposable
{
    readonly Window window;
    readonly HwndSource source;
    readonly nint handle;
    bool enabled;
    const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, NoActivate = 0x10, NoOwnerZOrder = 0x200;
    static readonly nint Bottom = new(1);

    public DesktopLayer(Window window)
    {
        this.window = window; handle = new WindowInteropHelper(window).Handle;
        source = HwndSource.FromHwnd(handle) ?? throw new InvalidOperationException("Вікно ще не створено.");
        source.AddHook(WindowMessage);
    }

    public bool IsAttached => enabled && GetWindow(handle, 4) == GetShellWindow();

    public void Apply(bool desktop)
    {
        if (desktop && GetShellWindow() == 0) throw new InvalidOperationException("Робочий стіл Windows ще не доступний.");
        enabled = desktop;
        window.Topmost = false;
        window.ShowInTaskbar = !desktop;
        // GWLP_HWNDPARENT ownership is intentionally used for a top-level window.
        // SetParent/WS_CHILD would break WPF placement and keyboard behavior across DPI contexts.
        new WindowInteropHelper(window).Owner = desktop ? GetShellWindow() : 0;
        if (desktop) Lower();
    }

    public void Lower()
    {
        if (enabled && !SetWindowPos(handle, Bottom, 0, 0, 0, 0, NoSize | NoMove | NoActivate | NoOwnerZOrder))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (enabled && message == 0x0046 && lParam != 0) // WM_WINDOWPOSCHANGING
        {
            var position = Marshal.PtrToStructure<WindowPosition>(lParam);
            if ((position.Flags & NoZOrder) == 0)
            {
                position.InsertAfter = Bottom; position.Flags |= NoOwnerZOrder;
                Marshal.StructureToPtr(position, lParam, false);
            }
        }
        return 0;
    }

    public void Dispose() => source.RemoveHook(WindowMessage);

    [StructLayout(LayoutKind.Sequential)] struct WindowPosition
    {
        public nint Window, InsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll")] static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}
