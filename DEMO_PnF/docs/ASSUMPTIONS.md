# DEMO_PnF assumptions

This project is a functional simulation demonstrator. It is not production
machine software and must not be used for commissioning without a validated
functional specification, risk assessment, I/O list, electrical drawings,
safety program, and acceptance tests.

## Plant model

- The ring has 12 logical zones and three permanent carriers.
- Carrier 1, 2, and 3 initialize in zones 4, 8, and 12.
- Load is zone 1, Build is zone 5, and Unload is zone 9.
- A move pulse defaults to 500 ms. An eligible carrier moves at most one zone
  per pulse and only into a zone that was free at the start of that pulse.
- Adjacent carriers may move conservatively on successive pulses instead of
  shifting as one train. This simplifies deterministic collision prevention.
- Load adds a part to an empty carrier. Build marks a loaded carrier built.
  Unload counts and removes a built part. The carrier then remains in the ring.
- Station processing is a timed simulation: 2 s Load, 4 s Build, 2 s Unload.
- Carriers are held independently during station work. Other eligible carriers
  continue to move.

The zone count, carrier count, station positions, and default times are design
defaults for this demonstrator. A real installation may need more zones,
switches, accumulation rules, carrier identification hardware, recipes, and
station handshakes.

## Control behavior

- `START` latches simulated operation; `STOP` stops movement.
- `AUTO` enables timed movement.
- `MANUAL` disables timed movement; `STEP` advances one simulated move.
- `RESET` stops the system, clears products/counters/faults, and restores the
  initial carrier positions.
- `ACK` clears zone, station, jam, sequence, and invariant faults.
- `Sim_FaultZone` accepts 1 through 12.
- `Sim_FaultStation` accepts 1 through 3.
- `Sim_JamCarrier` accepts 1 through 3.
- Any injected fault stops movement until acknowledged or reset.
- A loaded but unbuilt carrier at Unload latches a sequence fault.
- Internal carrier/zone mismatch latches an invariant fault and increments the
  collision counter.
- Blocked-carrier status is diagnostic only; normal accumulation may cause it.

## Controller/simulation boundary

- `FB_PnF_Control` owns modes, station sequencing, movement requests, faults,
  and commands.
- `FB_PnF_PlantSim` owns carrier positions, station timers, simulated feedback,
  product state changes, counters, and collision invariants.
- `FB_PnF_SelfTest` drives the public command interface and observes results.
- `DB_PnF.Out_*` and `DB_PnF.Io_*` form the boundary that would be mapped to
  physical I/O or drive/station interfaces in a production implementation.
- `FC_PnF_HmiRead` and `FC_PnF_HmiWrite` mirror the Unified controls/status to
  fixed marker addresses. This permits the generated Unified PC Runtime's
  non-integrated IP connection to use absolute addressing while the controller
  and simulation retain optimized symbolic data blocks.

## Hardware and communication

- The generated PLC is an S7-1516-3 PN/DP V4.0, selected as a supported
  S7-1500 target for PLCSIM Advanced.
- No physical I/O modules are configured. All process data reside in `DB_PnF`.
- The HMI connection uses the WinCC Unified S7-1200/1500 communication driver
  and a placeholder PLC address of `192.168.0.1`.
- IP addresses and PLCSIM Advanced virtual Ethernet adapter settings must be
  adapted to the local simulation environment.

## Deliberately excluded

- Switch routing, bypass tracks, buffer FIFO/LIFO logic, and deadlock avoidance.
- Safety functions, emergency stops, safe motion, and failsafe hardware.
- Real drive telegrams, motor starters, fieldbus diagnostics, and physical I/O.
- Product recipes, persistent production records, and authentication design.
- Mechanical timing, chain dynamics, encoder positioning, and sensor debounce.
