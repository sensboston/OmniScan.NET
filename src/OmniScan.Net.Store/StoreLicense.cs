using System;
using System.Threading.Tasks;

namespace OmniScan.Net.Store;

/// <summary>
/// The license of the Store package. The trial never expires: it only puts a TRIAL mark on the scans.
/// A copy without an active Store license (installed some other way) counts as a trial too.
/// </summary>
public static class StoreLicense
{
    /// <summary>The program's page in the Store, where the full version is bought.</summary>
    public static readonly Uri StorePage = new("ms-windows-store://pdp/?productid=9PPP63F7TPP9");

    /// <summary>The Store's page for rating and reviewing the program.</summary>
    public static readonly Uri ReviewPage = new("ms-windows-store://review/?ProductId=9PPP63F7TPP9");

    private static readonly Guid IStoreContextStatics = new("9C06EE5F-15C0-4E72-9330-D6191CEBD19C");

    /// <summary>
    /// Whether the scans get the TRIAL mark. When the Store cannot be asked at all the answer is no:
    /// a paid copy must never be marked because of a Store failure.
    /// </summary>
    public static async Task<bool> IsTrialAsync()
    {
        IntPtr statics = IntPtr.Zero, context = IntPtr.Zero, operation = IntPtr.Zero, license = IntPtr.Zero;
        try
        {
            statics = WinRt.Statics("Windows.Services.Store.StoreContext", IStoreContextStatics);
            context = WinRt.CallObject(statics, 6);          // GetDefault
            operation = WinRt.CallObject(context, 11);       // GetAppLicenseAsync
            await WinRt.WaitAsync(operation).ConfigureAwait(false);
            license = WinRt.ObjectResult(operation);
            bool active = WinRt.CallBool(license, 7);        // IsActive
            bool trial = WinRt.CallBool(license, 8);         // IsTrial
            return trial || !active;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
        finally
        {
            WinRt.Release(license);
            WinRt.Release(operation);
            WinRt.Release(context);
            WinRt.Release(statics);
        }
    }
}
