# HMI connection startup toggle

Small Windows-only WinUI 3 utility for the open TIA Portal project. It reads
`HMI_Beschichtung / HMI_Verbindung_1 / DisabledAtStartup`, displays the stored
value, and can save only `false`.

The WinUI application runs on .NET 10. Its separate .NET Framework 4.8 bridge
uses Siemens Openness, because Openness must not run inside a .NET 10 process.
The bridge attaches to an already-open TIA Portal project; it never opens,
closes, or silently switches projects. It validates the selected Portal PID
and exact project path before accessing the HMI.

## Build

Requirements:

- Windows 10/11 x64
- .NET SDK 10.0.400 or later within the 10.0 feature band
- TIA Portal V21 with Openness enabled
- Siemens V21 assemblies at
  `C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48`
- NuGet access to `Microsoft.WindowsAppSDK`

From this directory:

```powershell
dotnet restore HmiConnectionStartup.slnx
dotnet build HmiConnectionStartup.slnx -m:1 -c Release
```

Run `WinUI\bin\Release\net10.0-windows10.0.19041.0\win-x64\HmiConnectionStartup.exe`.
The build copies the .NET Framework bridge and its managed dependencies next
to the WinUI application.

## Use

1. Open the intended project in TIA Portal.
2. Start the utility and choose the matching open project (multiple Portal
   processes are listed separately).
3. Select **Wert aus Projekt lesen**. The first read may display TIA Portal's
   Openness access prompt; grant access in Portal if appropriate.
4. To enable the connection at Runtime startup, check **Verbindung beim Startup aktivieren** and select
   **Geänderten Wert speichern?**. Confirm the **Geänderte Konfiguration speichern?** prompt to write the change;
   canceling leaves the project untouched.
5. The utility saves the open project and reads the value back. Compile the HMI
   and download it to the target device for the change to take effect at
   Runtime.

The utility does not start or stop Runtime, download to a device, edit any
other connection, or change the value to `true`. If the save/readback fails,
the app reports the error and asks for a fresh read before another attempt.
