# DEMO_PnF

TIA Portal V21 simulation demonstrator for an S7-1500 Power & Free ring.
Three reusable carriers circulate through 12 zones and stop independently at
one Load station, one Build station, and one Unload station.

The controller and simulated plant use an explicit command/feedback boundary.
The same controller can therefore be adapted to physical I/O later, but this
project is not production machine software. Read `docs/ASSUMPTIONS.md`.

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
cd DEMO_PnF
.\scripts\generate-project.ps1 -Overwrite
```

The process:

1. Combines the modular SCL sources into `output\DEMO_PnF.scl`.
2. Builds the V21 Openness generator.
3. Creates the PLC and WinCC Unified PC devices on one PROFINET subnet.
4. Creates a local UMAC user with Full access, imports the controller,
   plant simulation and self-test blocks, and generates the Unified screens.
5. Compiles PLC and HMI software.
6. Saves `output\DEMO_PnF.zap21`.

Generation details are written to `output\generation.log`. Compile states and
archive verification are written to `output\verification-summary.txt`.

If catalog discovery cannot select WinCC Unified PC Runtime V21, copy its
TypeIdentifier from TIA Portal and pass it explicitly:

```powershell
.\scripts\generate-project.ps1 -Overwrite `
  -HmiTypeIdentifier "OrderNumber:.../21.0..."
```

## Demo credentials

These values are simulation-only and are not suitable for a real machine.

| Item | Value |
| --- | --- |
| UMAC project user | `DemoAdmin` |
| UMAC password | `DemoPnF!Admin2026` |
| PLC master secret | `DemoPnF!PlcSim2026` |
| Unified runtime password | `DemoPnF!Rt2026` |
| PLC IP placeholder | `192.168.0.1` |
| HMI IP placeholder | `192.168.0.2` |

## Functional sequence

The ring contains permanent carriers. Products do not appear as independent
transport objects:

1. An empty carrier stops in zone 1. Load runs for `Config_LoadTime` and sets
   `HasPart`.
2. The carrier continues clockwise to zone 5. Build runs for
   `Config_BuildTime` and sets `Built`.
3. The carrier continues to zone 9. Unload runs for `Config_UnloadTime`,
   increments `Status_CompletedProducts`, and makes the carrier empty again.
4. The carrier returns to Load through zones 10..12.

Each move pulse advances an eligible carrier by one zone. A held or blocked
carrier does not prevent unrelated carriers from moving. A carrier never
overwrites an occupied destination zone.

## Run with PLCSIM Advanced

1. Retrieve `output\DEMO_PnF.zap21` in TIA Portal V21.
2. Create and start an S7-1500 virtual instance compatible with the configured
   CPU.
3. Adapt the CPU and Unified connection IP addresses to the PLCSIM Advanced
   virtual Ethernet adapter.
4. Compile hardware/software and download to the virtual PLC.
5. Start the WinCC Unified PC simulation.
6. Open `Overview`, press `RESET`, select `AUTO`, then press `START`.
7. Watch the three carrier IDs circulate and the Part/Built/Held indicators
   change at Load, Build and Unload.

If HMI compile reports a runtime password policy error, open the Unified device
in TIA Portal, set a runtime password that matches the confirmation field, and
compile the HMI software again. A documented value is `DemoPnF!Rt2026`.

`AUTO` uses `Config_MoveInterval`. In `MANUAL`, start the controller and press
`STEP` for one movement pulse. `STOP` freezes transport and station commands;
`RESET` clears products, counters and faults and restores the three initial
carrier positions.

## Deterministic self-test

Press `SELF TEST` on Overview. The test temporarily applies short simulation
times, resets and starts the ring, then verifies:

- Load, Build and Unload occur in order and at least two products complete.
- Another carrier moves while a station holds one carrier.
- Injecting a zone fault stops the controller and ACK clears it.
- Automatic operation restarts after fault acknowledgement.
- STOP and one MANUAL/STEP movement work.
- Carrier-to-zone invariants remain valid and the collision counter stays zero.

The yellow, green and red lamps show active, passed and failed. `TEST STEP`
shows progress. The normal timing configuration is restored when the test
finishes. A complete test takes less than 30 seconds with the supplied model.

## Fault injection

The Overview input fields accept:

- Zone fault: `1..12`
- Station fault: `1..3` (`1=Load`, `2=Build`, `3=Unload`)
- Jam carrier: `1..3`

Any injected fault stops operation. Enter `0`, press `ACK`, then press `START`
to resume. `RESET` also clears all injected faults. The Alarms screen contains
the Unified alarm view.

## Default configuration

- CPU: S7-1516-3 PN/DP V4.0
- Zones: 12
- Carriers: 3, initialized at zones 4, 8 and 12
- Stations: Load=1, Build=5, Unload=9
- Move interval: 500 ms
- Load / Build / Unload: 2 s / 4 s / 2 s
- Blocked indication: 20 unsuccessful movement pulses

## Source structure

- `plc`: types, shared interface DB, controller, plant simulation, and self-test.
- `generator`: C# V21 Openness project generator.
- `scripts`: source assembly, generator build, and project generation.
- `assets`: layout references used to place the overview graphics.
- `docs`: assumptions and engineering limitations.
- `output`: generated source, TIA project, logs, and `.zap21` archive.

## Safety boundary

This is demonstrator code, not a validated control specification. It contains
no safety program, emergency-stop processing, safe motion, drive control, or
physical I/O diagnostics. Do not use it on machinery until a qualified
automation and safety team has completed the functional specification, risk
assessment, electrical design, safety program, commissioning tests, and
validation.
