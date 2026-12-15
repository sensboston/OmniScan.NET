# Microsoft Store package

`store\build.ps1` builds `store\out\OmniScan.NET_<version>_x64.msix` for upload to Partner Center:
the full program (`dotnet publish -p:Store=true`, .NET runtime inside), `Package.appxmanifest` with the
version from `Directory.Build.props`, and the images in `Assets` (drawn by `make_assets.py`).
Needs the Windows SDK (makeappx, makepri). The Store signs the package.

To try the package here (Developer Mode on):

    store\build.ps1
    Add-AppxPackage -Register store\out\layout\AppxManifest.xml

What the Store build does differently (`STORE` in the code, project `OmniScan.Net.Store`):

- no update check: the Store updates the package;
- start with Windows is the package's startup task, not the Run key;
- the firewall rules for sharing the scanners are in the manifest;
- the Store license is asked; a trial marks the saved scans and offers the full version.
- once, in the fifth window session in which something was saved, a card asks to rate the program
  in the Store.

Other builds do not reference `OmniScan.Net.Store` and behave as before.
