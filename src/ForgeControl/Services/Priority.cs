using System.Diagnostics;

namespace ForgeControl.Services;

/// <summary>
/// Who gets the processor first when the PC is full: ForgeControl's window and cameras, before slicing and 3D models
/// made in the background. With room to spare it changes nothing.
/// </summary>
public static class Priority
{
    /// <summary>ForgeControl itself. Programs it starts don't inherit this.</summary>
    public static void RaiseOwn()
    {
        try { using var me = Process.GetCurrentProcess(); me.PriorityClass = ProcessPriorityClass.AboveNormal; }
        catch (Exception e) { Log.Warn("Couldn't put ForgeControl ahead of background work", e); }
    }

    /// <summary>A long job nobody is clicking in; programs it starts itself inherit it.</summary>
    public static void Lower(Process p)
    {
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* finished already */ }
    }
}
