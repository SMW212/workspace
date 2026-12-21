# Tankregelung assumptions

This project is a functional simulation demonstrator. It is not production
machine software and must not be used for commissioning without a validated
functional specification, risk assessment, I/O list, electrical drawings,
safety program, and acceptance tests.

## Plant model

- One tank with a 0 to 100 % level.
- Filling is a binary fill valve / pump command.
- Draining is a binary drain valve command, available in Hand only.
- A small natural outflow is always active in simulation so the two-point
  controller has something to correct.
- Default rates per PLC cycle: fill +0.08 %, drain -0.05 %, natural outflow
  -0.01 %.
- There is no analog scaling, flow measurement, or real I/O.

## Control behavior

- Mode 0 = Off, 1 = Hand, 2 = Auto.
- Auto uses a two-point controller with hysteresis.
- Fill turns on at `SetpointPct - HysteresisPct` and off at
  `SetpointPct + HysteresisPct`.
- Defaults: setpoint 60 %, hysteresis 3 %, LowLow 5 %, HighHigh 95 %.
- HighHigh latches `Fault` and blocks filling until the level is below 95 %
  and Reset is pressed.
- LowLow is a warning only; Auto may continue filling.
- Auto does not open the drain valve. Hand drain is blocked while Hand fill is
  pressed.

## HMI bridge

WinCC Unified tags in this generated project use absolute marker addresses
when symbolic DB access is not accepted by Openness. `FC_Tank_HmiRead` and
`FC_Tank_HmiWrite` copy those merkers to and from `DB_HMI_Tank`. First-scan
initialization copies the DB defaults for Mode, Setpoint, and Hysteresis into
the merkers so they are not overwritten with zero.

## Openness V21 limitations

These limits were established by reflecting over the V21 API assemblies and by
dumping every attribute of a generated project. They are the reason some steps
stay manual.

- **Encrypted transfer cannot be automated.** WinCC Unified enables it by
  default and then requires a runtime password. `HmiRuntimeSetting` exposes only
  `StartScreen`, `ScreenResolution`, `AutoLogOffURL`, `GMPEnabled`,
  `BitSelection`, the `CentralInputHint` / `CentralPanning` / `CentralZooming`
  interaction settings, `EnableLanguageCompatibleFontFamilies`,
  `GeneralESIGCommentsStrategy`, `LanguageAndFonts` and the nested
  `HmiExclusiveOperationSettings`, `HmiReportingSettings`,
  `HmiUnifiedTagSettings`, `HmiUpssRuntimeSettings`, `MaxLoginRuntimeSettings`,
  `OpcUaServerRuntimeSettings`, `ProcessDiagnosticsRuntimeSettings`,
  `RuntimeResourceSettings` and `TelemetryRuntimeSettings` objects. None of them
  covers transfer encryption or a password, the HMI device items expose no
  password attribute, and the Openness manual never mentions the option. The
  resulting two compile errors must be cleared in the TIA Portal UI.
- **Connection partners are read-only.** `HmiConnection.Partner`, `.Station` and
  `.Node` reject writes, and `set_InitialAddress` rejects every value with
  "Unsupported format for Initial Address". The address is instead configured
  through the driver properties `Physic.LocAddress`, `Physic.LocDeviceName` and
  `Protocol.RemStAddress`, from which TIA derives `InitialAddress` itself. The
  network-view link between connection and CPU therefore stays absent; the
  runtime resolves the peer from the address alone.
- **Symbolic DB access for HMI tags is rejected**, which is why the merker
  bridge below exists.
- **Compilation is incremental only.** `ICompilable` offers just `Compile()`,
  and a skipped compile reports zero errors, which can look like success. The
  generator's `--force-hmi` switch works around this by rewriting the start
  screen to mark the software as modified.

## Safety boundary

The controller contains no SIL/PL safety functions, no motor protection, and
no process interlocking beyond the HighHigh latch. Do not connect it to real
actuators.
