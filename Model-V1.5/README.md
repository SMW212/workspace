# Model V1.5

Simulation-focused TIA Portal V21 project for a Power & Free system with 42
segments, six switches, an S7-1500 controller, and WinCC Unified PC Runtime.

The project is generated through the TIA Portal V21 Openness API. See
`docs/ASSUMPTIONS.md` before using it.

## Prerequisites

- TIA Portal V21 with STEP 7 Professional and WinCC Unified Engineering.
- PLCSIM Advanced compatible with the configured S7-1500 firmware.
- Membership in the local `Siemens TIA Openness` Windows group.
- .NET SDK capable of building the .NET Framework 4.8 generator.
- TIA Portal V21 modular Openness libraries under
  `C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48`.

Log out and in again after being added to the Openness group.

## Generate the project

From PowerShell:

```powershell
cd Model-V1.5
.\scripts\generate-project.ps1 -Overwrite
```

The process:

1. Combines the modular SCL sources into `output\Model_V1_5.scl`.
2. Builds the V21 Openness generator.
3. Creates the PLC and WinCC Unified PC devices.
4. Generates PLC blocks, HMI tags, screens, and the discrete plant alarm.
5. Compiles PLC and HMI software.
6. Saves `output\Model V1.5.zap21`.

Generation details are written to `output\generation.log`; compile states and
archive verification are written to `output\verification-summary.txt`.

If catalog discovery cannot select the desired WinCC Unified PC Runtime entry,
copy its TypeIdentifier from TIA Portal and pass it explicitly:

```powershell
.\scripts\generate-project.ps1 -Overwrite `
  -HmiTypeIdentifier "OrderNumber:.../21.0..."
```

## Run with PLCSIM Advanced

1. Retrieve `output\Model V1.5.zap21` in TIA Portal V21.
2. Create and start an S7-1500 virtual instance compatible with the configured
   CPU.
3. Adapt the CPU and Unified connection IP addresses to the PLCSIM Advanced
   virtual Ethernet adapter.
4. Compile hardware/software and download to the virtual PLC.
5. Start the WinCC Unified PC simulation.
6. Open `Overview`, press and hold `START` briefly, and observe product movement.

`AUTO` uses the configured movement interval. In `MANUAL`, press `STEP` for
single-cycle movement. The diagnostics screen contains the alarm view and fault
injection guidance.

## Source structure

- `plc`: modular SCL types, equipment blocks, HMI DB, simulation, and OB1.
- `generator`: C# V21 Openness project generator.
- `scripts`: source assembly, generator build, and project generation.
- `assets`: original layout and target-overview references.
- `docs`: assumptions and engineering limitations.
- `output`: generated source, TIA project, logs, and `.zap21` archive.

## Safety boundary

This is demonstrator code based on images, not a validated control
specification. It contains no safety program and is not suitable for physical
machinery until reviewed and completed by qualified automation and safety
engineers.
