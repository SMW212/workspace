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
using Siemens.Engineering.HmiUnified.UI.Screens;
using Siemens.Engineering.HmiUnified.UI.Shapes;
using Siemens.Engineering.HmiUnified.UI.Widgets;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.HW.HardwareCatalog;

namespace TankregelungGenerator
{
    internal sealed class HmiSetup
    {
        private readonly Action<string> _log;
        private readonly GeneratorOptions _options;
        private int _tagFallbackCount;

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

            HmiConnection connection = EnsureConnection(software);
            Dictionary<string, HmiTag> tags = CreateHmiTags(software, connection);
            ConfigureRuntime(software, hmiDevice);
            CreateDiscreteAlarms(project, software, tags);
            CreateOverviewScreen(project, software, tags);
            CreateAlarmScreen(project, software);
            _log("Created Unified tags, alarms, Tank_Overview, and Alarms screens.");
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
                    settings.StartScreen = "Tank_Overview";
                    _log("HMI start screen: Tank_Overview");
                }
                catch (Exception exception)
                {
                    _log("Start screen skipped: " + exception.Message);
                }

                LogAllAttributes(settings, "RuntimeSettings");
                ApplyPasswordAttributes(settings, "RuntimeSettings");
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

        private void LogAllAttributes(IEngineeringObject target, string prefix)
        {
            try
            {
                _log(prefix + " type: " + target.GetType().FullName);
                foreach (EngineeringAttributeInfo info in target.GetAttributeInfos())
                {
                    string value;
                    try
                    {
                        object current = target.GetAttribute(info.Name);
                        value = current == null ? "<null>" : current.ToString();
                    }
                    catch (Exception exception)
                    {
                        value = "<unreadable: " + exception.Message + ">";
                    }

                    _log(prefix + " attribute: " + info.Name +
                        " | access=" + info.AccessMode +
                        " | value=" + value);
                }
            }
            catch (Exception exception)
            {
                _log(prefix + " attribute dump failed: " + exception.Message);
            }
        }

        private void ApplyPasswordAttributes(IEngineeringObject target, string prefix)
        {
            string password = Program.RuntimePassword;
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

        private HmiConnection EnsureConnection(HmiSoftware software)
        {
            HmiConnection connection =
                software.Connections.Find(Program.HmiConnectionName) ??
                software.Connections.Create(Program.HmiConnectionName);

            try
            {
                connection.CommunicationDriver = "SIMATIC S7 1200/1500";
            }
            catch (Exception exception)
            {
                _log("Communication driver retained at default: " + exception.Message);
            }

            // Partner, Station and Node are network-view links that Openness V21
            // exposes read-only. The runtime resolves the peer from InitialAddress,
            // which only accepts this exact key order and spelling.
            TrySetConnectionProperty(connection, "InitialAddress",
                "Version=16.0.0.0;" +
                "CommunicationInterface=Industrial Ethernet;" +
                "HostAccessPoint=S7ONLINE;" +
                "HostAddress=" + Program.HmiIp + ";" +
                "PlcAddress=" + Program.PlcIp + ";");

            try
            {
                connection.DisabledAtStartup = false;
                _log("HMI connection enabled at startup.");
            }
            catch (Exception exception)
            {
                _log("DisabledAtStartup retained at default: " + exception.Message);
            }

            ApplyDriverProperties(connection);

            _log("HMI connection " + connection.Name +
                " driver=" + connection.CommunicationDriver +
                " initialAddress=" + connection.InitialAddress +
                " disabledAtStartup=" + connection.DisabledAtStartup);
            return connection;
        }

        private void ApplyDriverProperties(HmiConnection connection)
        {
            Dictionary<string, string> wanted =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "Physic.LocAddress", Program.HmiIp },
                    { "Physic.LocDeviceName", "S7ONLINE" },
                    { "Protocol.RemStAddress", Program.PlcIp }
                };

            foreach (DriverProperty property in connection.DriverProperties)
            {
                string value;
                if (!wanted.TryGetValue(property.PropertyName ?? string.Empty, out value))
                    continue;

                try
                {
                    property.Value = value;
                    _log("Driver property " + property.PropertyName + "=" + value);
                }
                catch (Exception exception)
                {
                    _log("Driver property " + property.PropertyName +
                        " skipped: " + exception.Message);
                }
            }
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

            AddTag(tags, software, connection, "Tank_LevelPct",
                "DB_HMI_Tank.LevelPct", "real");
            AddTag(tags, software, connection, "Tank_SetpointPct",
                "DB_HMI_Tank.SetpointPct", "real");
            AddTag(tags, software, connection, "Tank_HysteresisPct",
                "DB_HMI_Tank.HysteresisPct", "real");
            AddTag(tags, software, connection, "Tank_Mode",
                "DB_HMI_Tank.Mode", "int");
            AddTag(tags, software, connection, "Tank_StartAuto",
                "DB_HMI_Tank.StartAuto", "bool");
            AddTag(tags, software, connection, "Tank_Stop",
                "DB_HMI_Tank.Stop", "bool");
            AddTag(tags, software, connection, "Tank_ManualFill",
                "DB_HMI_Tank.ManualFill", "bool");
            AddTag(tags, software, connection, "Tank_ManualDrain",
                "DB_HMI_Tank.ManualDrain", "bool");
            AddTag(tags, software, connection, "Tank_ResetFault",
                "DB_HMI_Tank.ResetFault", "bool");
            AddTag(tags, software, connection, "Tank_FillValveCmd",
                "DB_HMI_Tank.FillValveCmd", "bool");
            AddTag(tags, software, connection, "Tank_DrainValveCmd",
                "DB_HMI_Tank.DrainValveCmd", "bool");
            AddTag(tags, software, connection, "Tank_AutoActive",
                "DB_HMI_Tank.AutoActive", "bool");
            AddTag(tags, software, connection, "Tank_Fault",
                "DB_HMI_Tank.Fault", "bool");
            AddTag(tags, software, connection, "Tank_AlarmLowLow",
                "DB_HMI_Tank.AlarmLowLow", "bool");
            AddTag(tags, software, connection, "Tank_AlarmHighHigh",
                "DB_HMI_Tank.AlarmHighHigh", "bool");
            AddTag(tags, software, connection, "Tank_StatusCode",
                "DB_HMI_Tank.StatusCode", "int");

            int[] bandPercents = { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 };
            for (int index = 0; index < bandPercents.Length; index++)
            {
                string name = "Tank_LevelBand" + bandPercents[index];
                AddTag(tags, software, connection, name, name, "bool");
            }

            return tags;
        }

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
                "\"DB_HMI_Tank\"." + plcTag.Replace("DB_HMI_Tank.", string.Empty)
            };
            bool linked = false;
            if (plcTag.StartsWith("DB_HMI_Tank.", StringComparison.Ordinal))
            {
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
            }

            if (!linked)
            {
                _tagFallbackCount++;
                if (_tagFallbackCount <= 3)
                    _log("Absolute marker fallback for tag " + name);
                else if (_tagFallbackCount == 4)
                    _log("Further absolute marker fallbacks are suppressed.");
                string address = GetAbsoluteAddress(name);
                tag.Connection = connection.Name;
                tag.DataType = dataType;
                if (!string.IsNullOrWhiteSpace(address))
                {
                    tag.AccessMode = HmiAccessMode.AbsoluteAccess;
                    tag.Address = address;
                }
                else
                {
                    _log("No absolute address for tag " + name +
                        "; leaving it unlinked.");
                }
            }
            target[name] = tag;
        }

        private static string GetAbsoluteAddress(string name)
        {
            var addresses = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase)
            {
                { "Tank_StartAuto", "M0.0" },
                { "Tank_Stop", "M0.1" },
                { "Tank_ManualFill", "M0.2" },
                { "Tank_ManualDrain", "M0.3" },
                { "Tank_ResetFault", "M0.4" },
                { "Tank_Mode", "MW2" },
                { "Tank_SetpointPct", "MD4" },
                { "Tank_HysteresisPct", "MD8" },
                { "Tank_FillValveCmd", "M12.0" },
                { "Tank_DrainValveCmd", "M12.1" },
                { "Tank_AutoActive", "M12.2" },
                { "Tank_Fault", "M12.3" },
                { "Tank_AlarmLowLow", "M12.4" },
                { "Tank_AlarmHighHigh", "M12.5" },
                { "Tank_LevelPct", "MD16" },
                { "Tank_LevelBand10", "M20.0" },
                { "Tank_LevelBand20", "M20.1" },
                { "Tank_LevelBand30", "M20.2" },
                { "Tank_LevelBand40", "M20.3" },
                { "Tank_LevelBand50", "M20.4" },
                { "Tank_LevelBand60", "M20.5" },
                { "Tank_LevelBand70", "M20.6" },
                { "Tank_LevelBand80", "M20.7" },
                { "Tank_LevelBand90", "M21.0" },
                { "Tank_LevelBand100", "M21.1" },
                { "Tank_StatusCode", "MW22" }
            };
            string address;
            return addresses.TryGetValue(name, out address) ? address : null;
        }

        private void CreateDiscreteAlarms(
            Project project,
            HmiSoftware software,
            IDictionary<string, HmiTag> tags)
        {
            CreateAlarm(project, software, tags, "TankFault",
                "Tank_Fault", 16, "Tankregelung Stoerung - HighHigh oder nicht quittiert");
            CreateAlarm(project, software, tags, "TankHighHigh",
                "Tank_AlarmHighHigh", 12, "Tankfuellstand HighHigh");
            CreateAlarm(project, software, tags, "TankLowLow",
                "Tank_AlarmLowLow", 8, "Tankfuellstand LowLow");
        }

        private void CreateAlarm(
            Project project,
            HmiSoftware software,
            IDictionary<string, HmiTag> tags,
            string name,
            string tagName,
            byte priority,
            string text)
        {
            HmiDiscreteAlarm alarm =
                software.DiscreteAlarms.Find(name) ??
                software.DiscreteAlarms.Create(name);
            alarm.RaisedStateTag = tags[tagName].Name;
            alarm.RaisedStateTagBitNumber = 0;
            alarm.Priority = priority;
            try
            {
                SetText(project, alarm.EventText, text);
            }
            catch (Exception exception)
            {
                _log("Alarm event text skipped for " + name + ": " + exception.Message);
            }
        }

        private void CreateOverviewScreen(
            Project project,
            HmiSoftware software,
            IDictionary<string, HmiTag> tags)
        {
            HmiScreen screen = software.Screens.Find("Tank_Overview") ??
                software.Screens.Create("Tank_Overview");
            screen.Width = 1920;
            screen.Height = 1080;
            screen.BackColor = Color.FromArgb(224, 224, 224);

            AddText(project, screen, "Title",
                "Tankregelung S7-1500 / WinCC Unified V21",
                32, 18, 1100, 48, 28, Color.FromArgb(30, 30, 30));

            HmiRectangle faultBanner = AddRectangle(screen, "FaultBanner",
                32, 78, 1100, 44, Color.Firebrick, Color.DarkRed, 1);
            BindVisible(faultBanner, tags["Tank_Fault"].Name);
            HmiText faultText = AddText(project, screen, "FaultBannerText",
                "STOERUNG - Fuellen gesperrt, Reset nach Absenken",
                48, 86, 980, 28, 16, Color.White);
            try
            {
                BindVisible(faultText, tags["Tank_Fault"].Name);
            }
            catch (Exception exception)
            {
                _log("Fault banner text visibility skipped: " + exception.Message);
            }

            AddRectangle(screen, "TankShell",
                120, 160, 280, 560, Color.Gainsboro, Color.DimGray, 4);
            AddRectangle(screen, "TankInner",
                140, 180, 240, 500, Color.WhiteSmoke, Color.Gray, 1);

            int[] bands = { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 };
            for (int index = 0; index < bands.Length; index++)
            {
                int height = 48;
                int top = 180 + 500 - ((index + 1) * height);
                HmiRectangle band = AddRectangle(screen,
                    "LevelBand_" + bands[index],
                    142, top, 236, (uint)height,
                    Color.FromArgb(40, 110, 180), Color.Transparent, 0);
                BindVisible(band, tags["Tank_LevelBand" + bands[index]].Name);
            }

            AddRectangle(screen, "FillPipe",
                70, 210, 50, 24, Color.Silver, Color.DimGray, 2);
            AddCircle(screen, "FillValveBase", 70, 222, 18,
                Color.Gray, Color.Black);
            AddCircle(screen, "FillValveOn", 70, 222, 18,
                Color.LimeGreen, Color.Black, tags["Tank_FillValveCmd"].Name);
            AddText(project, screen, "FillValveLabel", "FUELLEN",
                28, 248, 90, 22, 11, Color.Black);

            AddRectangle(screen, "DrainPipe",
                230, 720, 24, 70, Color.Silver, Color.DimGray, 2);
            AddCircle(screen, "DrainValveBase", 242, 790, 18,
                Color.Gray, Color.Black);
            AddCircle(screen, "DrainValveOn", 242, 790, 18,
                Color.LimeGreen, Color.Black, tags["Tank_DrainValveCmd"].Name);
            AddText(project, screen, "DrainValveLabel", "ENTLEEREN",
                186, 816, 120, 22, 11, Color.Black);

            AddText(project, screen, "LevelLabel", "Fuellstand %",
                150, 690, 140, 24, 14, Color.Black);
            AddIoField(screen, "LevelValue", 290, 686, 90, 32,
                tags["Tank_LevelPct"].Name, HmiIOFieldType.Output);

            AddRectangle(screen, "OperatorPanel",
                520, 160, 860, 620, Color.WhiteSmoke, Color.Gray, 2);
            AddText(project, screen, "OperatorTitle", "BEDIENUNG",
                544, 176, 300, 32, 20, Color.Black);

            AddText(project, screen, "SetpointLabel", "Sollwert %",
                544, 230, 180, 24, 14, Color.Black);
            AddInputField(screen, "SetpointInput", 740, 224, 120, 36,
                tags["Tank_SetpointPct"].Name);

            AddText(project, screen, "HysteresisLabel", "Hysterese %",
                900, 230, 180, 24, 14, Color.Black);
            AddInputField(screen, "HysteresisInput", 1090, 224, 120, 36,
                tags["Tank_HysteresisPct"].Name);

            AddText(project, screen, "ModeLabel", "Betriebsart (0 Aus / 1 Hand / 2 Automatik)",
                544, 290, 520, 24, 14, Color.Black);
            AddInputField(screen, "ModeInput", 1090, 284, 120, 36,
                tags["Tank_Mode"].Name);

            AddText(project, screen, "StatusLabel", "Status 0 Aus / 1 Hand / 2 Auto aktiv / 3 Auto bereit / 4 Stoerung",
                544, 350, 780, 24, 13, Color.Black);
            AddIoField(screen, "StatusValue", 1090, 344, 120, 36,
                tags["Tank_StatusCode"].Name, HmiIOFieldType.Output);

            AddLamp(screen, "LampAuto", 560, 430,
                Color.LimeGreen, tags["Tank_AutoActive"].Name, 10);
            AddText(project, screen, "AutoLabel", "Automatik aktiv",
                590, 418, 180, 24, 14, Color.Black);
            AddLamp(screen, "LampLowLow", 800, 430,
                Color.Gold, tags["Tank_AlarmLowLow"].Name, 10);
            AddText(project, screen, "LowLowLabel", "LowLow",
                830, 418, 90, 24, 14, Color.Black);
            AddLamp(screen, "LampHighHigh", 960, 430,
                Color.OrangeRed, tags["Tank_AlarmHighHigh"].Name, 10);
            AddText(project, screen, "HighHighLabel", "HighHigh",
                990, 418, 110, 24, 14, Color.Black);
            AddLamp(screen, "LampFault", 1140, 430,
                Color.Red, tags["Tank_Fault"].Name, 10);
            AddText(project, screen, "FaultLabel", "Fault",
                1170, 418, 80, 24, 14, Color.Black);

            AddText(project, screen, "HintText",
                "Automatik: Fuellen EIN bei Soll-Hysterese, AUS bei Soll+Hysterese. " +
                "HighHigh 95 % setzt Stoerung.",
                544, 480, 800, 48, 14, Color.FromArgb(50, 50, 50));

            AddButton(project, screen, "StartAutoButton", "Start Auto",
                544, 560, 150, 56, Color.ForestGreen, tags["Tank_StartAuto"].Name);
            AddButton(project, screen, "StopButton", "Stop",
                710, 560, 140, 56, Color.Firebrick, tags["Tank_Stop"].Name);
            AddButton(project, screen, "ResetButton", "Reset",
                866, 560, 140, 56, Color.SteelBlue, tags["Tank_ResetFault"].Name);
            AddButton(project, screen, "ManualFillButton", "Fuellen Hand",
                544, 640, 230, 56, Color.DodgerBlue, tags["Tank_ManualFill"].Name);
            AddButton(project, screen, "ManualDrainButton", "Entleeren Hand",
                790, 640, 230, 56, Color.SlateGray, tags["Tank_ManualDrain"].Name);
        }

        private void CreateAlarmScreen(Project project, HmiSoftware software)
        {
            HmiScreen screen = software.Screens.Find("Alarms") ??
                software.Screens.Create("Alarms");
            screen.Width = 1920;
            screen.Height = 1080;
            screen.BackColor = Color.FromArgb(235, 235, 235);
            AddText(project, screen, "AlarmTitle",
                "Tankregelung - Alarme",
                35, 20, 1100, 50, 28, Color.Black);

            HmiAlarmControl alarmControl =
                screen.ScreenItems.Create<HmiAlarmControl>("AlarmView");
            alarmControl.Left = 35;
            alarmControl.Top = 100;
            alarmControl.Width = 1850;
            alarmControl.Height = 760;

            AddText(project, screen, "DiagnosticNote",
                "HighHigh setzt Fault und sperrt das Fuellventil. " +
                "Fuellstand unter 95 % bringen, dann Reset.",
                35, 900, 1350, 40, 16, Color.Black);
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

        private static HmiCircle AddCircle(
            HmiScreen screen, string name,
            int centerX, int centerY, uint radius,
            Color color, Color borderColor, string visibleTag = null)
        {
            HmiCircle circle = screen.ScreenItems.Create<HmiCircle>(name);
            circle.CenterX = centerX;
            circle.CenterY = centerY;
            circle.Radius = radius;
            circle.BackColor = color;
            circle.BorderColor = borderColor;
            circle.BorderWidth = 1;
            if (!string.IsNullOrWhiteSpace(visibleTag))
                BindVisible(circle, visibleTag);
            return circle;
        }

        private static HmiCircle AddLamp(
            HmiScreen screen, string name,
            int centerX, int centerY, Color color,
            string visibleTag, uint radius)
        {
            return AddCircle(screen, name, centerX, centerY, radius,
                color, Color.Black, visibleTag);
        }

        private static void AddIoField(
            HmiScreen screen, string name, int left, int top,
            uint width, uint height, string tagName, HmiIOFieldType type)
        {
            HmiIOField field = screen.ScreenItems.Create<HmiIOField>(name);
            field.Left = left;
            field.Top = top;
            field.Width = width;
            field.Height = height;
            field.IOFieldType = type;
            field.ProcessValue = tagName;
        }

        private static void AddInputField(
            HmiScreen screen, string name, int left, int top,
            uint width, uint height, string tagName)
        {
            AddIoField(screen, name, left, top, width, height,
                tagName, HmiIOFieldType.InputOutput);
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
