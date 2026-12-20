# Tankregelung

TIA Portal V21 simulation demonstrator for a simple tank level controller on
an S7-1500 with WinCC Unified PC Runtime. The plant model runs in the PLC so
the project can be tested with PLCSIM Advanced without I/O.

This is demonstrator software, not production machine code. Read
`docs/ASSUMPTIONS.md`.

## Prerequisites

- TIA Portal V21 with STEP 7 Professional and WinCC Unified Engineering.
- PLCSIM Advanced compatible with the configured S7-1500 firmware.
- Membership in the local `Siemens TIA Openness` Windows group.
- .NET SDK capable of building the .NET Framework 4.8 generator.
- TIA Portal V21 Openness libraries under
  `C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48`.

Log out and in again after being added to the Openness group. Close any open
TIA Portal instance that still has `output\TiaProject` loaded before
regenerating.

## Generate the project

From PowerShell:

```powershell
cd Tankregelung
.\scripts\generate-project.ps1 -Overwrite
```

The process:

1. Backs up an existing `output\Tankregelung.zap21` with a timestamp.
2. Combines the modular SCL sources into `output\Tankregelung.scl`.
3. Builds the V21 Openness generator.
4. Creates the PLC and WinCC Unified PC devices.
5. Plugs an "IE General" Ethernet card into the Unified PC station and puts both
   stations on the `PN_Tankregelung` subnet.
6. Creates the `HMI_Verbindung_1` connection and binds all HMI tags to it.
7. Imports the controller, tank simulation, and HMI merker bridge.
8. Generates the `Tank_Overview` and `Alarms` screens.
9. Compiles PLC and HMI software.
10. Saves `output\Tankregelung.zap21`.

Generation details are written to `output\generation.log`. Compile states and
archive verification are written to `output\verification-summary.txt`.

## Required manual step: encrypted transfer

The generated project reports **two HMI compile errors** about a runtime
password that does not match its confirmation and does not meet the password
policy. This is expected and does not indicate a broken project.

WinCC Unified enables encrypted transfer by default, and encrypted transfer
requires a runtime password. TIA Portal Openness V21 exposes neither the option
nor the password: `HmiRuntimeSetting` has no matching property, the HMI device
items carry no password attribute, and the Openness manual does not mention
encrypted transfer at all. It therefore cannot be automated.

Close the loop once per generated project:

1. Open `output\TiaProject\Tankregelung\Tankregelung.ap21`.
2. Go to `HMI_Unified_PC` > Runtime settings > General > Encrypted transfer.
3. Disable encrypted transfer.
4. Leave TIA Portal open and run:

```powershell
.\scripts\finalize-project.ps1
```

`finalize-project.ps1` attaches to the open TIA Portal instance, or opens the
saved project when none is running, compiles PLC and HMI software, saves, and
writes a fresh `output\Tankregelung.zap21`. Results go to
`output\attach-compile.log`; `RESULT HMI errors=0` means the archive is clean.

TIA Portal skips software compilation when nothing changed, and a skipped run
also reports zero errors. Pass `-ForceHmi` to mark the HMI software as modified
so the compiler really validates it again.

If catalog discovery cannot select WinCC Unified PC Runtime V21, copy its
TypeIdentifier from TIA Portal and pass it explicitly:

```powershell
.\scripts\generate-project.ps1 -Overwrite `
  -HmiTypeIdentifier "OrderNumber:6AV2 155-xxxxx-xxxx/21.0.0.0"
```

## Demo credentials

These values are simulation-only and are not suitable for a real machine.

| Item | Value |
| --- | --- |
| UMAC project user | `DemoAdmin` |
| UMAC password | `TankReg!Admin2026` |
| PLC master secret | `TankReg!PlcSim2026` |
| PLC IP placeholder | `192.168.0.19` |
| HMI IP placeholder | `192.168.0.20` |

With encrypted transfer disabled the Unified runtime needs no password. If you
prefer to keep encrypted transfer enabled, set a runtime password and its
confirmation manually; `TankReg!Rt2026` satisfies the policy.

## Operating the overview

1. Retrieve `output\Tankregelung.zap21` in TIA Portal V21.
2. Create and start an S7-1500 virtual instance compatible with the configured
   CPU.
3. Adapt the CPU and Unified connection IP addresses to the PLCSIM Advanced
   virtual Ethernet adapter.
4. Compile hardware/software and download to the virtual PLC.
5. Start the WinCC Unified PC simulation.
6. Open `Tank_Overview`.
7. Set Betriebsart to `2`, press `Start Auto`.
8. The simulated level climbs to the setpoint band (default 60 % +/- 3 %).
9. Change the setpoint, for example to 75 %, and confirm that filling follows.
10. In Hand mode, hold `Fuellen Hand` until HighHigh (95 %). Fault latches and
    filling is blocked. Lower the level with `Entleeren Hand`, then `Reset`.

## Diagnostics

The generator has three inspection modes besides normal generation:

| Argument | Purpose |
| --- | --- |
| `--attach-dump` | Dumps every attribute of all devices, modules, nodes, connections, driver properties, the HMI software, and all nested runtime settings to `output\attach-dump.log`. Attaches to a running TIA Portal instance, or add `--open <project.ap21>` to read a saved project. |
| `--attach-compile` | Compiles and re-archives an existing project. Used by `finalize-project.ps1`. |
| `--force-hmi` | Marks the HMI software as modified so `--attach-compile` performs a real compile instead of a skipped one. |

Attaching to a running instance triggers an Openness access prompt in TIA
Portal that has to be confirmed once.

## Source structure

- `plc`: HMI DB, control FB, plant simulation, merker bridge, and OB1.
- `generator`: C# V21 Openness project generator.
- `scripts`: source assembly, generator build, project generation, and
  finalization.
- `docs`: assumptions and engineering limitations.
- `output`: generated source, TIA project, logs, and `.zap21` archive.

The original import-only SCL package remains under `src/tank` and
`build/Tankregelung_SCL_Quellen.scl`.

## Safety boundary

This is demonstrator code, not a validated control specification. It contains
no safety program, emergency-stop processing, or physical I/O diagnostics. Do
not use it on machinery until a qualified automation and safety team has
completed the functional specification, risk assessment, electrical design,
safety program, commissioning tests, and validation.
