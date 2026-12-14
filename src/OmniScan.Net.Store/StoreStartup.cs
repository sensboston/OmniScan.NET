using System;
using System.Threading.Tasks;

namespace OmniScan.Net.Store;

/// <summary>
/// Start with Windows for the Store package. A packaged program cannot use the Run key (its folder changes
/// with every update); it declares a startup task in its manifest and turns it on and off here.
/// The task starts the program without arguments; <see cref="StartedByTask"/> tells it apart.
/// </summary>
public static class StoreStartup
{
    /// <summary>The TaskId of the startup task in the package manifest.</summary>
    public const string TaskId = "OmniScanServer";

    private static readonly Guid IStartupTaskStatics = new("EE5B60BD-A148-41A7-B26E-E8B88A1E62F8");
    private static readonly Guid IAppInstanceStatics = new("9D11E77F-9EA6-47AF-A6EC-46784C5BA254");

    private const int ActivationKindStartupTask = 1020;
    private const int StateDisabledByUser = 1;
    private const int StateEnabled = 2;
    private const int StateDisabledByPolicy = 3;
    private const int StateEnabledByPolicy = 4;

    /// <summary>Whether this process was started by the startup task (at sign-in).</summary>
    public static bool StartedByTask()
    {
        IntPtr statics = IntPtr.Zero, args = IntPtr.Zero;
        try
        {
            statics = WinRt.Statics("Windows.ApplicationModel.AppInstance", IAppInstanceStatics);
            args = WinRt.CallObject(statics, 7);              // GetActivatedEventArgs
            return args != IntPtr.Zero && WinRt.CallInt(args, 6) == ActivationKindStartupTask;   // Kind
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
        finally
        {
            WinRt.Release(args);
            WinRt.Release(statics);
        }
    }

    /// <summary>
    /// Turns the start with Windows on or off. Turned off by the person in Task Manager or by a policy,
    /// it stays as it is: only they can change it there.
    /// </summary>
    public static async Task SetAsync(bool enabled)
    {
        IntPtr statics = IntPtr.Zero, find = IntPtr.Zero, task = IntPtr.Zero, request = IntPtr.Zero;
        try
        {
            statics = WinRt.Statics("Windows.ApplicationModel.StartupTask", IStartupTaskStatics);
            find = WinRt.CallObject(statics, 7, TaskId);      // GetAsync
            await WinRt.WaitAsync(find).ConfigureAwait(false);
            task = WinRt.ObjectResult(find);
            int state = WinRt.CallInt(task, 8);               // State
            if (state is StateDisabledByUser or StateDisabledByPolicy or StateEnabledByPolicy)
                return;
            if (enabled && state != StateEnabled)
            {
                request = WinRt.CallObject(task, 6);          // RequestEnableAsync
                await WinRt.WaitAsync(request).ConfigureAwait(false);
            }
            else if (!enabled && state == StateEnabled)
            {
                WinRt.CallVoid(task, 7);                      // Disable
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Not fatal: sharing still works for this session.
        }
        finally
        {
            WinRt.Release(request);
            WinRt.Release(task);
            WinRt.Release(find);
            WinRt.Release(statics);
        }
    }
}
