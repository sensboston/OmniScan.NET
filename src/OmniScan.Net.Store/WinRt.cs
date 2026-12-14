using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace OmniScan.Net.Store;

/// <summary>
/// The few Windows Runtime calls of the Store package, made directly through the interface tables. A C#/WinRT
/// projection of Windows.Services.Store would pull in most of the Windows SDK; three calls do not need it.
/// Slot numbers count the six methods of IInspectable.
/// </summary>
internal static class WinRt
{
    private static readonly Guid IAsyncInfo = new("00000036-0000-0000-C000-000000000046");

    private const int AsyncStarted = 0;
    private const int AsyncCompleted = 1;

    /// <summary>The activation factory of a runtime class, as the given statics interface; release it after use.</summary>
    public static IntPtr Statics(string className, Guid iid)
    {
        IntPtr name = IntPtr.Zero;
        try
        {
            Check(WindowsCreateString(className, className.Length, out name));
            Check(RoGetActivationFactory(name, iid, out IntPtr factory));
            return factory;
        }
        finally
        {
            if (name != IntPtr.Zero)
                WindowsDeleteString(name);
        }
    }

    /// <summary>Calls a method without arguments that returns an object (or an async operation).</summary>
    public static unsafe IntPtr CallObject(IntPtr self, int slot)
    {
        IntPtr result;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Method(self, slot))(self, &result));
        return result;
    }

    /// <summary>Calls a method with one string argument that returns an object (or an async operation).</summary>
    public static unsafe IntPtr CallObject(IntPtr self, int slot, string argument)
    {
        IntPtr text = IntPtr.Zero;
        try
        {
            Check(WindowsCreateString(argument, argument.Length, out text));
            IntPtr result;
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Method(self, slot))(self, text, &result));
            return result;
        }
        finally
        {
            if (text != IntPtr.Zero)
                WindowsDeleteString(text);
        }
    }

    public static unsafe bool CallBool(IntPtr self, int slot)
    {
        byte result;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)Method(self, slot))(self, &result));
        return result != 0;
    }

    public static unsafe int CallInt(IntPtr self, int slot)
    {
        int result;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Method(self, slot))(self, &result));
        return result;
    }

    public static unsafe void CallVoid(IntPtr self, int slot) =>
        Check(((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(self, slot))(self));

    /// <summary>
    /// Waits for an IAsyncOperation and releases it. Its status is asked now and then (a completion handler
    /// would be a COM object of our own); these operations take a fraction of a second.
    /// </summary>
    public static async Task WaitAsync(IntPtr operation)
    {
        Check(Marshal.QueryInterface(operation, in IAsyncInfo, out IntPtr info));
        try
        {
            for (int delay = 10; ; delay = Math.Min(delay * 2, 200))
            {
                int status = CallInt(info, 7);
                if (status == AsyncCompleted)
                    return;
                if (status != AsyncStarted)
                    throw new COMException("The operation did not complete.", CallInt(info, 8));
                await Task.Delay(delay).ConfigureAwait(false);
            }
        }
        finally
        {
            Marshal.Release(info);
        }
    }

    /// <summary>The result of a completed IAsyncOperation of an object (GetResults).</summary>
    public static IntPtr ObjectResult(IntPtr operation) => CallObject(operation, 8);

    /// <summary>The result of a completed IAsyncOperation of an enumeration or number (GetResults).</summary>
    public static int IntResult(IntPtr operation) => CallInt(operation, 8);

    public static void Release(IntPtr p)
    {
        if (p != IntPtr.Zero)
            Marshal.Release(p);
    }

    private static unsafe IntPtr Method(IntPtr self, int slot) => (*(IntPtr**)self)[slot];

    private static void Check(int hr)
    {
        if (hr < 0)
            Marshal.ThrowExceptionForHR(hr);
    }

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, in Guid iid, out IntPtr factory);

    [DllImport("combase.dll", PreserveSig = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);
}
