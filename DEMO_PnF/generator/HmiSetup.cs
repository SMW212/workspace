using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Security;
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiAlarm;
using Siemens.Engineering.HmiUnified.HmiConnections;
using Siemens.Engineering.HmiUnified.HmiTags;
using Siemens.Engineering.HmiUnified.RuntimeSettings;
using Siemens.Engineering.HmiUnified.UI.Controls;
using Siemens.Engineering.HmiUnified.UI.Dynamization;
using Siemens.Engineering.HmiUnified.UI.Enum;
using Siemens.Engineering.HmiUnified.UI.Events;
using Siemens.Engineering.HmiUnified.UI.Screens;
using Siemens.Engineering.HmiUnified.UI.Shapes;
using Siemens.Engineering.HmiUnified.UI.Widgets;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.HW.HardwareCatalog;

namespace DemoPnfGenerator
{
    internal sealed class HmiSetup
    {
        private readonly Action<string> _log;
        private readonly GeneratorOptions _options;

        public HmiSetup(Action<string> log, GeneratorOptions options)
        {
            _log = log;
            _options = options;
        }

        public Device CreateUnifiedDevice(TiaPortal portal, Project project)
        {
            if (!string.IsNullOrWhiteSpace(_options.HmiTypeIdentifier))
            {
                Device explicitDevice = project.Devices.CreateWithItem(
                    _options.HmiTypeIdentifier, null, null);
                explicitDevice.Name = Program.HmiDeviceName;
                _log("Created WinCC Unified PC device from --hmi-type: " +
                    _options.HmiTypeIdentifier);
                return explicitDevice;
            }

            List<CatalogEntry> candidates = new List<CatalogEntry>();
            foreach (string query in new[]
            {
                "SIMATIC Unified PC",
                "WinCC Unified PC",
                "Unified PC",
                "WinCC Unified PC Runtime",
                "RT Unified",
                "Unified"
            })
            {
                try
                {
                    foreach (CatalogEntry entry in portal.HardwareCatalog.Find(query))
                    {
                        if (!candidates.Any(item =>
                            item.TypeIdentifier == entry.TypeIdentifier))
                            candidates.Add(entry);
                    }
                }
                catch (Exception exception)
                {
                    _log("Catalog query '" + query + "' failed: " + exception.Message);
                }
            }

            List<CatalogEntry> ordered = candidates
                .Where(IsUnifiedPcCandidate)
                .OrderByDescending(item => IsVersion21(item.Version))
                .ThenByDescending(IsSimaticUnifiedPcStation)
                .ThenByDescending(IsWinccUnifiedRuntime)
                .ToList();

            _log("Unified catalog candidates: " + ordered.Count);
            foreach (CatalogEntry entry in ordered)
            {
                _log("  " + entry.TypeIdentifier + " | " + entry.TypeName +
                    " | " + entry.Description + " | " + entry.Version);
                try
                {
                    Device device = project.Devices.CreateWithItem(
                        entry.TypeIdentifier, null, null);
                    device.Name = Program.HmiDeviceName;
                    _log("Created WinCC Unified PC device: " + entry.TypeIdentifier);
                    return device;
                }
                catch (Exception exception)
                {
                    _log("  Candidate rejected: " + exception.Message);
                }
            }

            throw new InvalidOperationException(
                "No creatable WinCC Unified PC Runtime V21 catalog entry was found. " +
                "Run again with --hmi-type and a TypeIdentifier shown by TIA Portal.");
        }

        public void Build(Project project, Device hmiDevice, Device plcDevice)
        {
            HmiSoftware software = PlcSetup.FindSoftware<HmiSoftware>(hmiDevice);
            if (software == null)
            {
                LogDeviceTree(hmiDevice);
                throw new InvalidOperationException(
                    "WinCC Unified software was not found below the HMI device.");
            }

            HmiConnection connection = EnsureConnection(software, plcDevice);
            Dictionary<string, HmiTag> tags = CreateHmiTags(software, connection);
            ConfigureRuntime(software, hmiDevice);
            CreateDiscreteAlarm(project, software, tags);
            CreateOverviewScreen(project, software, tags);
            CreateAlarmScreen(project, software);
            _log("Created Unified tags, alarm, overview, and alarms screens.");
        }

        private void LogDeviceTree(HardwareObject root)
        {
            Queue<HardwareObject> queue = new Queue<HardwareObject>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                HardwareObject current = queue.Dequeue();
                SoftwareContainer container = current.GetService<SoftwareContainer>();
                string softwareName = container != null && container.Software != null
                    ? container.Software.GetType().Name
                    : "-";
                _log("HMI tree: " + current.Name + " | " + current.TypeIdentifier +
                    " | software=" + softwareName);
                foreach (DeviceItem child in current.DeviceItems)
                    queue.Enqueue(child);
            }
        }

        private void ConfigureRuntime(HmiSoftware software, Device hmiDevice)
        {
            HmiRuntimeSetting settings = software.RuntimeSettings;
            if (settings != null)
            {
                try
                {
                    settings.StartScreen = "Overview";
                    _log("HMI start screen: Overview");
                }
                catch (Exception exception)
                {
                    _log("Start screen skipped: " + exception.Message);
                }

                ApplyPasswordAttributes(settings, "RuntimeSettings");
                IEngineeringObject runtimeObject = settings;
                foreach (EngineeringCompositionInfo composition in runtimeObject.GetCompositionInfos())
                    _log("Runtime composition: " + composition.Name);
            }

            ApplyPasswordAttributes(hmiDevice, "HmiDevice");
            Queue<HardwareObject> queue = new Queue<HardwareObject>();
            queue.Enqueue(hmiDevice);
            while (queue.Count > 0)
            {
                HardwareObject current = queue.Dequeue();
                ApplyPasswordAttributes(current, "HmiTree:" + current.Name);
                foreach (DeviceItem child in current.DeviceItems)
                    queue.Enqueue(child);
            }
        }

        private void ApplyPasswordAttributes(IEngineeringObject target, string prefix)
        {
            string password = "DemoPnF!Rt2026";
            foreach (EngineeringAttributeInfo info in target.GetAttributeInfos())
            {
                string name = info.Name ?? string.Empty;
                if (name.IndexOf("Password", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("Kennwort", StringComparison.OrdinalIgnoreCase) < 0 &&
                    name.IndexOf("Confirm", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                _log(prefix + " password-related attribute: " + name);
                try
                {
                    target.SetAttribute(name, password);
                    _log(prefix + " set " + name);
                }
                catch (Exception exception)
                {
                    try
                    {
                        target.SetAttribute(name, Program.ToSecureString(password));
                        _log(prefix + " set secure " + name);
                    }
                    catch (Exception inner)
                    {
                        _log(prefix + " skipped " + name + ": " + exception.Message +
                            " / " + inner.Message);
                    }
                }
            }
        }

        private HmiConnection EnsureConnection(HmiSoftware software, Device plcDevice)
        {
            HmiConnection connection =
                software.Connections.Find("PLC_Connection") ??
                software.Connections.Create("PLC_Connection");

            try
            {
                connection.CommunicationDriver = "SIMATIC S7 1200/1500";
            }
            catch (Exception exception)
            {
                _log("Communication driver retained at default: " + exception.Message);
            }

            TrySetConnectionProperty(connection, "Partner", Program.PlcItemName);
            TrySetConnectionProperty(connection, "Partner", plcDevice.Name);
            TrySetConnectionProperty(connection, "Station", plcDevice.Name);
            TrySetConnectionProperty(connection, "Node", "PN/IE_1");
            TrySetConnectionProperty(connection, "InitialAddress",
                "CommunicationInterface = Industrial Ethernet;" +
                "HostAddress = " + Program.PlcIp + ";" +
                "PlcRack = 0;" +
                "PlcIsCyclicOperation = true;");

            _log("HMI connection driver=" + connection.CommunicationDriver +
                " partner=" + connection.Partner +
                " station=" + connection.Station);
            return connection;
        }

        private void TrySetConnectionProperty(
            HmiConnection connection, string name, string value)
        {
            try
            {
                connection.SetAttribute(name, value);
                _log("HMI connection " + name + "=" + value);
            }
            catch (Exception exception)
            {
                if (name == "InitialAddress")
                {
                    try
                    {
                        connection.InitialAddress = value;
                        _log("HMI connection InitialAddress=" + value);
                        return;
                    }
                    catch (Exception inner)
                    {
                        _log("HMI connection InitialAddress skipped: " + inner.Message);
                        return;
                    }
                }
                _log("HMI connection " + name + " skipped: " + exception.Message);
            }
        }

        private Dictionary<string, HmiTag> CreateHmiTags(
            HmiSoftware software, HmiConnection connection)
        {
            Dictionary<string, HmiTag> tags =
                new Dictionary<string, HmiTag>(StringComparer.OrdinalIgnoreCase);

            AddTag(tags, software, connection, "Cmd_Start",
                "DB_PnF.Cmd_Start", "bool");
            AddTag(tags, software, connection, "Cmd_Stop",
                "DB_PnF.Cmd_Stop", "bool");
            AddTag(tags, software, connection, "Cmd_Reset",
                "DB_PnF.Cmd_Reset", "bool");
            AddTag(tags, software, connection, "Cmd_Auto",
                "DB_PnF.Cmd_Auto", "bool");
            AddTag(tags, software, connection, "Cmd_Manual",
                "DB_PnF.Cmd_Manual", "bool");
            AddTag(tags, software, connection, "Cmd_Step",
                "DB_PnF.Cmd_Step", "bool");
            AddTag(tags, software, connection, "Cmd_Acknowledge",
                "DB_PnF.Cmd_Acknowledge", "bool");
            AddTag(tags, software, connection, "Cmd_RunSelfTest",
                "DB_PnF.Cmd_RunSelfTest", "bool");
            AddTag(tags, software, connection, "Sim_FaultZone",
                "DB_PnF.Sim_FaultZone", "int");
            AddTag(tags, software, connection, "Sim_FaultStation",
                "DB_PnF.Sim_FaultStation", "int");
            AddTag(tags, software, connection, "Sim_JamCarrier",
                "DB_PnF.Sim_JamCarrier", "int");
            AddTag(tags, software, connection, "Status_Running",
                "DB_PnF.Status_Running", "bool");
            AddTag(tags, software, connection, "Status_Auto",
                "DB_PnF.Status_Auto", "bool");
            AddTag(tags, software, connection, "Status_Manual",
                "DB_PnF.Status_Manual", "bool");
            AddTag(tags, software, connection, "Status_Fault",
                "DB_PnF.Status_Fault", "bool");
            AddTag(tags, software, connection, "Status_Ready",
                "DB_PnF.Status_Ready", "bool");
            AddTag(tags, software, connection, "Status_Blocked",
                "DB_PnF.Status_Blocked", "bool");
            AddTag(tags, software, connection, "Status_LoadedProducts",
                "DB_PnF.Status_LoadedProducts", "int");
            AddTag(tags, software, connection, "Status_BuiltProducts",
                "DB_PnF.Status_BuiltProducts", "int");
            AddTag(tags, software, connection, "Status_CompletedProducts",
                "DB_PnF.Status_CompletedProducts", "dint");
            AddTag(tags, software, connection, "Status_CollisionCount",
                "DB_PnF.Status_CollisionCount", "dint");
            AddTag(tags, software, connection, "Test_Active",
                "DB_PnF.Test_Active", "bool");
            AddTag(tags, software, connection, "Test_Passed",
                "DB_PnF.Test_Passed", "bool");
            AddTag(tags, software, connection, "Test_Failed",
                "DB_PnF.Test_Failed", "bool");
            AddTag(tags, software, connection, "Test_Step",
                "DB_PnF.Test_Step", "int");
            for (int index = 1; index <= OverviewLayout.ZoneCount; index++)
            {
                string suffix = index.ToString("00", CultureInfo.InvariantCulture);
                AddTag(tags, software, connection,
                    "Zone_" + suffix + "_Occupied",
                    "DB_PnF.Zones[" + index + "].Occupied",
                    "bool");
                AddTag(tags, software, connection,
                    "Zone_" + suffix + "_Fault",
                    "DB_PnF.Zones[" + index + "].Fault",
                    "bool");
                AddTag(tags, software, connection,
                    "Zone_" + suffix + "_CarrierId",
                    "DB_PnF.Zones[" + index + "].CarrierId",
                    "int");
            }

            for (int index = 1; index <= 3; index++)
            {
                string suffix = index.ToString("00", CultureInfo.InvariantCulture);
                AddTag(tags, software, connection,
                    "Carrier_" + suffix + "_Zone",
                    "DB_PnF.Carriers[" + index + "].Zone",
                    "int");
                AddTag(tags, software, connection,
                    "Carrier_" + suffix + "_HasPart",
                    "DB_PnF.Carriers[" + index + "].HasPart",
                    "bool");
                AddTag(tags, software, connection,
                    "Carrier_" + suffix + "_Built",
                    "DB_PnF.Carriers[" + index + "].Built",
                    "bool");
                AddTag(tags, software, connection,
                    "Carrier_" + suffix + "_Held",
                    "DB_PnF.Carriers[" + index + "].Held",
                    "bool");
                AddTag(tags, software, connection,
                    "Station_" + suffix + "_State",
                    "DB_PnF.Stations[" + index + "].State",
                    "int");
                AddTag(tags, software, connection,
                    "Station_" + suffix + "_Active",
                    "DB_PnF.Stations[" + index + "].Active",
                    "bool");
                AddTag(tags, software, connection,
                    "Station_" + suffix + "_Fault",
                    "DB_PnF.Stations[" + index + "].Fault",
                    "bool");
                AddTag(tags, software, connection,
                    "Station_" + suffix + "_CarrierId",
                    "DB_PnF.Stations[" + index + "].CarrierId",
                    "int");
            }

            return tags;
        }

        private int _tagFallbackCount;

        private void AddTag(
            IDictionary<string, HmiTag> target,
            HmiSoftware software,
            HmiConnection connection,
            string name,
            string plcTag,
            string dataType)
        {
            HmiTag tag = software.Tags.Find(name) ?? software.Tags.Create(name);
            string[] candidates =
            {
                plcTag,
                "\"DB_PnF\"." + plcTag.Substring("DB_PnF.".Length)
            };
            bool linked = false;
            for (int index = 0; index < candidates.Length && !linked; index++)
            {
                try
                {
                    tag.Connection = connection.Name;
                    tag.PlcTag = candidates[index];
                    linked = true;
                }
                catch (Exception)
                {
                }
            }

            if (!linked)
            {
                _tagFallbackCount++;
                if (_tagFallbackCount <= 3)
                    _log("Absolute marker fallback for tag " + name);
                else if (_tagFallbackCount == 4)
                    _log("Further absolute marker fallbacks are suppressed.");
                string address = GetAbsoluteAddress(name);
                if (string.IsNullOrWhiteSpace(address))
                    throw new InvalidOperationException(
                        "No absolute HMI address is defined for tag " + name + ".");
                tag.Connection = connection.Name;
                tag.DataType = dataType;
                tag.AccessMode = HmiAccessMode.AbsoluteAccess;
                tag.Address = address;
            }
            target[name] = tag;
        }

        private static string GetAbsoluteAddress(string name)
        {
            var fixedAddresses = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase)
            {
                { "Cmd_Start", "M0.0" },
                { "Cmd_Stop", "M0.1" },
                { "Cmd_Reset", "M0.2" },
                { "Cmd_Auto", "M0.3" },
                { "Cmd_Manual", "M0.4" },
                { "Cmd_Step", "M0.5" },
                { "Cmd_Acknowledge", "M0.6" },
                { "Cmd_RunSelfTest", "M0.7" },
                { "Sim_FaultZone", "MW2" },
                { "Sim_FaultStation", "MW4" },
                { "Sim_JamCarrier", "MW6" },
                { "Status_Running", "M10.0" },
                { "Status_Auto", "M10.1" },
                { "Status_Manual", "M10.2" },
                { "Status_Fault", "M10.3" },
                { "Status_Ready", "M10.4" },
                { "Status_Blocked", "M10.5" },
                { "Status_LoadedProducts", "MW30" },
                { "Status_BuiltProducts", "MW32" },
                { "Status_CompletedProducts", "MD34" },
                { "Status_CollisionCount", "MD38" },
                { "Test_Active", "M11.0" },
                { "Test_Passed", "M11.1" },
                { "Test_Failed", "M11.2" },
                { "Test_Step", "MW42" }
            };
            string address;
            if (fixedAddresses.TryGetValue(name, out address))
                return address;

            string[] parts = name.Split('_');
            int index;
            if (parts.Length == 3 &&
                int.TryParse(parts[1], out index))
            {
                int zeroBased = index - 1;
                if (parts[0] == "Zone")
                {
                    if (parts[2] == "Occupied")
                        return BitAddress(20, zeroBased);
                    if (parts[2] == "Fault")
                        return BitAddress(22, zeroBased);
                    if (parts[2] == "CarrierId")
                        return "MW" + (50 + (zeroBased * 2));
                }
                if (parts[0] == "Carrier")
                {
                    if (parts[2] == "Zone")
                        return "MW" + (80 + (zeroBased * 2));
                    if (parts[2] == "HasPart")
                        return BitAddress(24, zeroBased);
                    if (parts[2] == "Built")
                        return BitAddress(24, 3 + zeroBased);
                    if (parts[2] == "Held")
                        return BitAddress(24, 6 + zeroBased);
                }
                if (parts[0] == "Station")
                {
                    if (parts[2] == "State")
                        return "MW" + (90 + (zeroBased * 2));
                    if (parts[2] == "CarrierId")
                        return "MW" + (96 + (zeroBased * 2));
                    if (parts[2] == "Active")
                        return BitAddress(26, zeroBased);
                    if (parts[2] == "Fault")
                        return BitAddress(26, 3 + zeroBased);
                }
            }
            return null;
        }

        private static string BitAddress(int startByte, int bitOffset)
        {
            return "M" + (startByte + (bitOffset / 8)) + "." + (bitOffset % 8);
        }

        private void CreateDiscreteAlarm(
            Project project,
            HmiSoftware software,
            IDictionary<string, HmiTag> tags)
        {
            HmiDiscreteAlarm alarm =
                software.DiscreteAlarms.Find("PlantFault") ??
                software.DiscreteAlarms.Create("PlantFault");
            alarm.RaisedStateTag = tags["Status_Fault"].Name;
            alarm.RaisedStateTagBitNumber = 0;
            alarm.Priority = 10;
            try
            {
                SetText(project, alarm.EventText,
                    "Power and Free system fault");
            }
            catch (Exception exception)
            {
                _log("Alarm event text skipped: " + exception.Message);
            }
        }

        private void CreateOverviewScreen(
            Project project,
            HmiSoftware software,
            IDictionary<string, HmiTag> tags)
        {
            HmiScreen screen = software.Screens.Find("Overview") ??
                software.Screens.Create("Overview");
            screen.Width = 1920;
            screen.Height = 1080;
            screen.BackColor = Color.FromArgb(224, 224, 224);

            AddText(project, screen, "Title",
                "S7-1500 Power & Free Ring - Load / Build / Unload",
                28, 16, 1120, 48, 28, Color.FromArgb(30, 30, 30));

            AddText(project, screen, "ModeLabel", "MODE / STATUS",
                1180, 16, 240, 24, 14, Color.Black);
            AddLamp(screen, "LampRunning", 1200, 64,
                Color.LimeGreen, tags["Status_Running"].Name);
            AddText(project, screen, "RunningLabel", "RUNNING",
                1230, 52, 100, 24, 13, Color.Black);
            AddLamp(screen, "LampFault", 1340, 64,
                Color.Red, tags["Status_Fault"].Name);
            AddText(project, screen, "FaultLabel", "FAULT",
                1370, 52, 70, 24, 13, Color.Black);
            AddLamp(screen, "LampBlocked", 1470, 64,
                Color.Orange, tags["Status_Blocked"].Name);
            AddText(project, screen, "BlockedLabel", "BLOCKED",
                1500, 52, 90, 24, 13, Color.Black);

            AddText(project, screen, "LoadedLabel", "LOADED",
                1600, 12, 80, 22, 11, Color.Black);
            AddIoField(screen, "LoadedCount", 1600, 38, 70, 32,
                tags["Status_LoadedProducts"].Name);
            AddText(project, screen, "BuiltLabel", "BUILT",
                1680, 12, 70, 22, 11, Color.Black);
            AddIoField(screen, "BuiltCount", 1680, 38, 70, 32,
                tags["Status_BuiltProducts"].Name);
            AddText(project, screen, "DoneLabel", "DONE",
                1760, 12, 70, 22, 11, Color.Black);
            AddIoField(screen, "CompletedCount", 1760, 38, 110, 32,
                tags["Status_CompletedProducts"].Name);

            for (int index = 0; index < OverviewLayout.Tracks.Length; index++)
            {
                TrackBox track = OverviewLayout.Tracks[index];
                AddRectangle(screen, track.Name,
                    track.Left, track.Top, (uint)track.Width, (uint)track.Height,
                    track.Fill, track.Border, 2);
            }

            AddText(project, screen, "DirectionLabel",
                "Clockwise carrier flow", 760, 740, 300, 30, 15,
                Color.FromArgb(50, 50, 50));
            AddText(project, screen, "ReturnLabel", "EMPTY CARRIER RETURN",
                760, 908, 310, 24, 13, Color.FromArgb(50, 50, 50));

            for (int index = 0; index < OverviewLayout.Stations.Length; index++)
            {
                StationBox station = OverviewLayout.Stations[index];
                AddStation(project, screen, station);
            }

            for (int index = 1; index <= OverviewLayout.ZoneCount; index++)
            {
                string suffix = index.ToString("00", CultureInfo.InvariantCulture);
                int x = OverviewLayout.SegmentX[index - 1];
                int y = OverviewLayout.SegmentY[index - 1];
                AddRectangle(screen, "ZoneBase_" + suffix,
                    x, y, 70, 52, Color.WhiteSmoke, Color.DimGray, 2);
                HmiRectangle occupied = AddRectangle(screen,
                    "ZoneOccupied_" + suffix,
                    x + 3, y + 3, 64, 46,
                    Color.FromArgb(80, 180, 90), Color.Transparent, 0);
                BindVisible(occupied, tags["Zone_" + suffix + "_Occupied"].Name);
                AddText(project, screen, "ZoneLabel_" + suffix, "Z" + index,
                    x + 5, y + 4, 28, 18, 10, Color.Black);
                AddIoField(screen, "ZoneCarrier_" + suffix,
                    x + 31, y + 24, 34, 22,
                    tags["Zone_" + suffix + "_CarrierId"].Name);
                AddLamp(screen, "ZoneFault_" + suffix,
                    x + 61, y + 8, Color.Red,
                    tags["Zone_" + suffix + "_Fault"].Name, 6);
            }

            string[] stationNames = { "LOAD", "BUILD", "UNLOAD" };
            int[] stationX = { 285, 765, 1380 };
            int[] stationY = { 690, 315, 690 };
            for (int index = 1; index <= 3; index++)
            {
                string suffix = index.ToString("00", CultureInfo.InvariantCulture);
                AddLamp(screen, "StationActive_" + suffix,
                    stationX[index - 1], stationY[index - 1],
                    Color.LimeGreen, tags["Station_" + suffix + "_Active"].Name, 9);
                AddLamp(screen, "StationFault_" + suffix,
                    stationX[index - 1] + 32, stationY[index - 1],
                    Color.Red, tags["Station_" + suffix + "_Fault"].Name, 9);
                AddText(project, screen, "StationStateLabel_" + suffix,
                    stationNames[index - 1] + " STATE",
                    stationX[index - 1] + 55, stationY[index - 1] - 16,
                    105, 20, 10, Color.Black);
                AddIoField(screen, "StationState_" + suffix,
                    stationX[index - 1] + 55, stationY[index - 1] + 6,
                    45, 24, tags["Station_" + suffix + "_State"].Name);
                AddIoField(screen, "StationCarrier_" + suffix,
                    stationX[index - 1] + 110, stationY[index - 1] + 6,
                    45, 24, tags["Station_" + suffix + "_CarrierId"].Name);
            }

            AddText(project, screen, "CarrierSummaryTitle", "CARRIER STATUS",
                690, 455, 240, 28, 16, Color.Black);
            for (int index = 1; index <= 3; index++)
            {
                string suffix = index.ToString("00", CultureInfo.InvariantCulture);
                int y = 500 + ((index - 1) * 62);
                AddText(project, screen, "CarrierLabel_" + suffix,
                    "C" + index + "  ZONE", 640, y, 100, 24, 12, Color.Black);
                AddIoField(screen, "CarrierZone_" + suffix,
                    745, y - 3, 55, 28, tags["Carrier_" + suffix + "_Zone"].Name);
                AddText(project, screen, "CarrierPartLabel_" + suffix,
                    "PART", 820, y, 50, 22, 11, Color.Black);
                AddLamp(screen, "CarrierPart_" + suffix,
                    885, y + 10, Color.Gold,
                    tags["Carrier_" + suffix + "_HasPart"].Name, 8);
                AddText(project, screen, "CarrierBuiltLabel_" + suffix,
                    "BUILT", 915, y, 55, 22, 11, Color.Black);
                AddLamp(screen, "CarrierBuilt_" + suffix,
                    985, y + 10, Color.DodgerBlue,
                    tags["Carrier_" + suffix + "_Built"].Name, 8);
                AddText(project, screen, "CarrierHeldLabel_" + suffix,
                    "HELD", 1015, y, 50, 22, 11, Color.Black);
                AddLamp(screen, "CarrierHeld_" + suffix,
                    1080, y + 10, Color.Orange,
                    tags["Carrier_" + suffix + "_Held"].Name, 8);
            }

            AddText(project, screen, "FaultInjectionLabel",
                "FAULT INJECTION (0=off)", 1110, 915, 230, 22, 12, Color.Black);
            AddText(project, screen, "FaultZoneLabel", "Zone 1..12",
                1110, 940, 95, 20, 10, Color.Black);
            AddInputField(screen, "FaultZoneInput", 1210, 936, 60, 28,
                tags["Sim_FaultZone"].Name);
            AddText(project, screen, "FaultStationLabel", "Station 1..3",
                1280, 940, 100, 20, 10, Color.Black);
            AddInputField(screen, "FaultStationInput", 1385, 936, 60, 28,
                tags["Sim_FaultStation"].Name);
            AddText(project, screen, "JamCarrierLabel", "Jam carrier 1..3",
                1455, 940, 120, 20, 10, Color.Black);
            AddInputField(screen, "JamCarrierInput", 1580, 936, 60, 28,
                tags["Sim_JamCarrier"].Name);

            AddButton(project, screen, "StartButton", "START",
                30, 990, 110, 48, Color.ForestGreen, tags["Cmd_Start"].Name);
            AddButton(project, screen, "StopButton", "STOP",
                150, 990, 110, 48, Color.Firebrick, tags["Cmd_Stop"].Name);
            AddButton(project, screen, "ResetButton", "RESET",
                270, 990, 110, 48, Color.SteelBlue, tags["Cmd_Reset"].Name);
            AddButton(project, screen, "AutoButton", "AUTO",
                400, 990, 110, 48, Color.DarkOrange, tags["Cmd_Auto"].Name);
            AddButton(project, screen, "ManualButton", "MANUAL",
                520, 990, 120, 48, Color.DarkOrange, tags["Cmd_Manual"].Name);
            AddButton(project, screen, "StepButton", "STEP",
                650, 990, 110, 48, Color.SlateGray, tags["Cmd_Step"].Name);
            AddButton(project, screen, "AckButton", "ACK",
                770, 990, 110, 48, Color.MediumPurple,
                tags["Cmd_Acknowledge"].Name);
            AddButton(project, screen, "SelfTestButton", "SELF TEST",
                900, 990, 150, 48, Color.Teal, tags["Cmd_RunSelfTest"].Name);
            AddLamp(screen, "SelfTestActiveLamp", 1075, 1005,
                Color.Gold, tags["Test_Active"].Name, 8);
            AddLamp(screen, "SelfTestPassLamp", 1105, 1005,
                Color.LimeGreen, tags["Test_Passed"].Name, 8);
            AddLamp(screen, "SelfTestFailLamp", 1135, 1005,
                Color.Red, tags["Test_Failed"].Name, 8);
            AddText(project, screen, "SelfTestStepLabel", "TEST STEP",
                1160, 992, 80, 20, 10, Color.Black);
            AddIoField(screen, "SelfTestStep", 1240, 990, 55, 30,
                tags["Test_Step"].Name);
            AddButton(project, screen, "AlarmNavigation", "ALARMS",
                1660, 990, 220, 48, Color.DimGray, null);
        }

        private void CreateAlarmScreen(Project project, HmiSoftware software)
        {
            HmiScreen screen = software.Screens.Find("Alarms") ??
                software.Screens.Create("Alarms");
            screen.Width = 1920;
            screen.Height = 1080;
            screen.BackColor = Color.FromArgb(235, 235, 235);
            AddText(project, screen, "AlarmTitle",
                "DEMO_PnF - Alarms and Diagnostics",
                35, 20, 1100, 50, 28, Color.Black);

            HmiAlarmControl alarmControl =
                screen.ScreenItems.Create<HmiAlarmControl>("AlarmView");
            alarmControl.Left = 35;
            alarmControl.Top = 100;
            alarmControl.Width = 1850;
            alarmControl.Height = 760;

            AddText(project, screen, "DiagnosticNote",
                "Simulation fault injection: set zone 1..12, station 1..3, " +
                "or jam carrier 1..3 on Overview. ACK clears injected faults.",
                35, 900, 1350, 40, 16, Color.Black);

            AddButton(project, screen,
                "OverviewNavigation", "OVERVIEW",
                1510, 930, 330, 60, Color.DimGray, null);
        }

        private static HmiRectangle AddRectangle(
            HmiScreen screen, string name, int left, int top,
            uint width, uint height, Color backColor,
            Color borderColor, byte borderWidth)
        {
            HmiRectangle rectangle =
                screen.ScreenItems.Create<HmiRectangle>(name);
            rectangle.Left = left;
            rectangle.Top = top;
            rectangle.Width = width;
            rectangle.Height = height;
            rectangle.BackColor = backColor;
            rectangle.BorderColor = borderColor;
            rectangle.BorderWidth = borderWidth;
            return rectangle;
        }

        private static HmiText AddText(
            Project project, HmiScreen screen, string name, string value,
            int left, int top, uint width, uint height,
            float fontSize, Color color)
        {
            HmiText text = screen.ScreenItems.Create<HmiText>(name);
            text.Left = left;
            text.Top = top;
            text.Width = width;
            text.Height = height;
            text.ForeColor = color;
            text.Font.Size = fontSize;
            SetText(project, text.Text, value);
            return text;
        }

        private static HmiButton AddButton(
            Project project, HmiScreen screen, string name, string caption,
            int left, int top, uint width, uint height,
            Color backColor, string pressedTag)
        {
            HmiButton button = screen.ScreenItems.Create<HmiButton>(name);
            button.Left = left;
            button.Top = top;
            button.Width = width;
            button.Height = height;
            button.BackColor = backColor;
            button.ForeColor = Color.White;
            button.Font.Size = 16;
            SetText(project, button.Text, caption);
            if (!string.IsNullOrWhiteSpace(pressedTag))
            {
                var state = button.PressedStateTags.Create();
                state.Tag = pressedTag;
                state.BitNumber = 0;
            }
            return button;
        }

        private static void AddStation(Project project, HmiScreen screen, StationBox station)
        {
            string key = station.Name.Replace(" ", "_");
            AddRectangle(screen, "Station_" + key,
                station.Left, station.Top, (uint)station.Width, (uint)station.Height,
                Color.WhiteSmoke, Color.IndianRed, 2);
            AddText(project, screen, "StationText_" + key, station.Name,
                station.Left + 6, station.Top + 8,
                (uint)(station.Width - 12), (uint)(station.Height - 14),
                12, Color.Black);
        }

        private static void AddSwitch(
            Project project,
            HmiScreen screen,
            IDictionary<string, HmiTag> tags,
            int index,
            int centerX,
            int centerY)
        {
            string suffix = index.ToString("00", CultureInfo.InvariantCulture);
            HmiCircle body = screen.ScreenItems.Create<HmiCircle>(
                "SwitchBody_" + suffix);
            body.CenterX = centerX;
            body.CenterY = centerY;
            body.Radius = 28;
            body.BackColor = Color.Magenta;
            body.BorderColor = Color.DarkMagenta;
            body.BorderWidth = 2;
            AddText(project, screen, "SwitchText_" + suffix,
                "W" + index, centerX - 16, centerY - 11,
                34, 22, 12, Color.White);
            AddLamp(screen, "SwitchPosition_" + suffix,
                centerX + 24, centerY - 28, Color.LimeGreen,
                tags["Switch_" + suffix + "_Position"].Name, 7);
            AddLamp(screen, "SwitchFault_" + suffix,
                centerX + 24, centerY + 10, Color.Red,
                tags["Switch_" + suffix + "_Fault"].Name, 7);
        }

        private static HmiCircle AddLamp(
            HmiScreen screen, string name,
            int centerX, int centerY, Color color,
            string visibleTag, uint radius = 9)
        {
            HmiCircle lamp = screen.ScreenItems.Create<HmiCircle>(name);
            lamp.CenterX = centerX;
            lamp.CenterY = centerY;
            lamp.Radius = radius;
            lamp.BackColor = color;
            lamp.BorderColor = Color.Black;
            lamp.BorderWidth = 1;
            BindVisible(lamp, visibleTag);
            return lamp;
        }

        private static void AddIoField(
            HmiScreen screen, string name, int left, int top,
            uint width, uint height, string tagName)
        {
            HmiIOField field = screen.ScreenItems.Create<HmiIOField>(name);
            field.Left = left;
            field.Top = top;
            field.Width = width;
            field.Height = height;
            field.IOFieldType = HmiIOFieldType.Output;
            field.ProcessValue = tagName;
        }

        private static void AddInputField(
            HmiScreen screen, string name, int left, int top,
            uint width, uint height, string tagName)
        {
            HmiIOField field = screen.ScreenItems.Create<HmiIOField>(name);
            field.Left = left;
            field.Top = top;
            field.Width = width;
            field.Height = height;
            field.IOFieldType = HmiIOFieldType.InputOutput;
            field.ProcessValue = tagName;
        }

        private static void BindVisible(
            Siemens.Engineering.HmiUnified.UI.UIBase item,
            string tagName)
        {
            TagDynamization dynamization =
                item.Dynamizations.Create<TagDynamization>("Visible");
            dynamization.Tag = tagName;
            dynamization.UseIndirectAddressing = false;
            dynamization.ReadOnly = true;
        }

        private static void SetText(
            Project project, MultilingualText multilingualText, string value)
        {
            Language language = project.LanguageSettings.Languages
                .Find(new CultureInfo("en-US"));
            if (language == null && project.LanguageSettings.Languages.Count > 0)
                language = project.LanguageSettings.Languages[0];
            if (language == null)
                throw new InvalidOperationException(
                    "The project does not contain an engineering language.");
            MultilingualTextItem item = multilingualText.Items.Find(language);
            if (item == null && multilingualText.Items.Count > 0)
                item = multilingualText.Items[0];
            if (item == null)
                throw new InvalidOperationException(
                    "The Unified object contains no multilingual text items.");

            string escaped = SecurityElement.Escape(value) ?? value;
            string[] formats =
            {
                "<body><p>" + escaped + "</p></body>",
                "<p>" + escaped + "</p>",
                value
            };
            Exception last = null;
            for (int index = 0; index < formats.Length; index++)
            {
                try
                {
                    item.Text = formats[index];
                    return;
                }
                catch (Exception exception)
                {
                    last = exception;
                }
            }

            if (last != null)
                throw new InvalidOperationException(
                    "Could not set HMI text '" + value + "'.", last);
        }

        private static bool IsUnifiedPcCandidate(CatalogEntry entry)
        {
            if (Contains(entry.TypeIdentifier, "6ES7") ||
                Contains(entry.TypeName, "Open Controller") ||
                Contains(entry.TypeName, "CPU 15"))
                return false;

            bool hmiArticle =
                Contains(entry.TypeIdentifier, "6AV2") ||
                Contains(entry.ArticleNumber, "6AV2");
            bool unifiedName =
                Contains(entry.TypeName, "Unified PC") ||
                Contains(entry.TypeName, "WinCC Unified");
            return hmiArticle && unifiedName;
        }

        private static bool IsSimaticUnifiedPcStation(CatalogEntry entry)
        {
            return Contains(entry.TypeName, "SIMATIC Unified PC") &&
                !Contains(entry.TypeName, "RT");
        }

        private static bool IsWinccUnifiedRuntime(CatalogEntry entry)
        {
            return Contains(entry.TypeName, "WinCC Unified PC RT") ||
                Contains(entry.TypeName, "WinCC Unified PC Runtime");
        }

        private static bool IsVersion21(string version)
        {
            return version != null &&
                version.StartsWith("21", StringComparison.OrdinalIgnoreCase);
        }

        private static bool Contains(string value, string search)
        {
            return value != null &&
                value.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
