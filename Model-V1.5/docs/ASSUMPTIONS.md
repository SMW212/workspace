# Model V1.5 assumptions

This project is a simulation demonstrator generated from two layout images. It
is not production machine software and must not be used for commissioning
without a validated functional specification, risk assessment, I/O list,
electrical drawings, safety program, and site acceptance tests.

## Plant model

- The system contains 42 logical transport segments and six switches
  (`Weichen`/distributors).
- Product flow is represented as one logical route from segment 1 to segment
  42. The drawn branches are visualized but not modeled as independent
  collision domains.
- Switches are associated with segments 4, 10, 20, 27, 33, and 39. Their
  displayed position alternates with the product ID to make both states
  observable in simulation.
- Products normally enter at segment 1. The right-side simulation infeed enters
  at segment 22.
- Automatic infeed inserts a product every fourth move pulse if the entry
  segment is free.
- A move pulse defaults to 750 ms. Products move at most one segment per pulse.
- The exit at segment 42 increments the completed-products counter.

## Inferred process stations

| Station | Segment | Dwell ticks |
| --- | ---: | ---: |
| Strahlkabine | 8 | 4 |
| Backen | 13 | 6 |
| FlashOff | 15 | 2 |
| NTO | 16 | 3 |
| KTU | 17 | 3 |
| Multi | 23 | 2 |
| Muro | 25 | 2 |
| HTO | 31 | 5 |
| ARK1 | 35 | 3 |
| ARK2 | 36 | 3 |

The labels and positions are inferred from the supplied images. Exact process
names, order, timing, and permissives require confirmation.

## Control behavior

- `START` latches simulated operation; `STOP` stops movement.
- `AUTO` enables timed movement and optional automatic infeed.
- `MANUAL` disables timed movement; `STEP` advances one simulated move.
- `RESET` stops the system and clears products, counters, and injected faults.
- `ACK` clears the simulation fault selectors.
- `Sim_FaultSegment` accepts 1 through 42.
- `Sim_FaultSwitch` accepts 1 through 6.
- Any injected fault stops movement until acknowledged or reset.

## Hardware and communication

- The generated PLC is an S7-1516-3 PN/DP V4.0, selected as a supported
  S7-1500 target for PLCSIM Advanced.
- No physical I/O modules are configured. All process inputs and outputs reside
  in `DB_PowerFree`.
- The HMI connection uses the WinCC Unified S7-1200/1500 communication driver
  and a placeholder PLC address of `192.168.0.1`.
- IP addresses and PLCSIM Advanced virtual Ethernet adapter settings must be
  adapted to the local simulation environment.

## Deliberately excluded

- Safety functions, emergency stops, safe motion, guard monitoring, and
  failsafe hardware.
- Real drive telegrams, motor starters, fieldbus diagnostics, and physical I/O.
- Product recipes, persistent production records, authentication design, and
  regulatory audit requirements.
- Throughput optimization, deadlock avoidance across physical branches, and
  recovery after partial mechanical movement.
