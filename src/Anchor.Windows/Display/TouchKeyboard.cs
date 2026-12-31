using System.Runtime.InteropServices;

namespace Anchor.Windows.Display;

/// <summary>
/// Asks Windows to show its touch keyboard. WPF does this by itself only when no keyboard is attached, which is never on a laptop.
/// Windows may still say no, for example if the user turned the touch keyboard off.
/// </summary>
public static class TouchKeyboard
{
    [ComImport, Guid("75CF2C57-9195-4931-8332-F0B409E916AF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInputPaneInterop
    {
        void Inspectable1(); void Inspectable2(); void Inspectable3(); // the three members every Windows Runtime class starts with
        [PreserveSig] int GetForWindow(nint hwnd, in Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object? pane);
    }

    [ComImport, Guid("8A6B3F26-7090-4793-944C-C3F2CDE26276"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInputPane2
    {
        void Inspectable1(); void Inspectable2(); void Inspectable3();
        [PreserveSig] int TryShow([MarshalAs(UnmanagedType.U1)] out bool shown);
    }

    [DllImport("combase", CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string text, int length, out nint handle);
    [DllImport("combase")] private static extern int WindowsDeleteString(nint handle);
    [DllImport("combase")] private static extern int RoGetActivationFactory(nint name, in Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object? factory);

    /// <summary>Returns whether Windows agreed. Never throws: the keyboard is a convenience.</summary>
    public static bool Show(nint window)
    {
        const string name = "Windows.UI.ViewManagement.InputPane";
        if (WindowsCreateString(name, name.Length, out var text) != 0) return false;
        try
        {
            return RoGetActivationFactory(text, typeof(IInputPaneInterop).GUID, out var factory) == 0 && factory is IInputPaneInterop interop
                && interop.GetForWindow(window, typeof(IInputPane2).GUID, out var pane) == 0 && pane is IInputPane2 keyboard
                && keyboard.TryShow(out var shown) == 0 && shown;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or EntryPointNotFoundException) { return false; }
        finally { WindowsDeleteString(text); }
    }
}
