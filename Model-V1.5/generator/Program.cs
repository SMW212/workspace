using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiAlarm;
using Siemens.Engineering.HmiUnified.HmiConnections;
using Siemens.Engineering.HmiUnified.HmiTags;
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
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.ExternalSources;

namespace ModelV15Generator
{
    internal static class Program
    {
        private const string ProjectName = "Model V1.5";
        private const string PlcDeviceName = "PLC_Model_V1_5";
        private const string PlcItemName = "PLC_1";
        private const string PlcType =
            "OrderNumber:6ES7 516-3AP03-0AB0/V4.0";

        private static int Main(string[] args)
        {
            try
            {
                GeneratorOptions options = GeneratorOptions.Parse(args);
                new ProjectGenerator(options).Run();
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("GENERATOR FAILED");
                Console.Error.WriteLine(exception);
                return 1;
            }
        }
    }

    internal sealed class GeneratorOptions
    {
        public string RootDirectory { get; private set; }
        public string HmiTypeIdentifier { get; private set; }
        public bool Overwrite { get; private set; }
        public bool WithUserInterface { get; private set; }

        public static GeneratorOptions Parse(string[] args)
        {
            string executableDirectory =
                Path.GetDirectoryName(typeof(GeneratorOptions).Assembly.Location);
            string defaultRoot = Path.GetFullPath(
                Path.Combine(executableDirectory, "..", "..", ".."));

            GeneratorOptions options = new GeneratorOptions
            {
                RootDirectory = defaultRoot,
                Overwrite = false,
                WithUserInterface = true
            };

            for (int index = 0; index < args.Length; index++)
            {
                string argument = args[index];
                if (argument == "--root" && index + 1 < args.Length)
                    options.RootDirectory = Path.GetFullPath(args[++index]);
                else if (argument == "--hmi-type" && index + 1 < args.Length)
                    options.HmiTypeIdentifier = args[++index];
                else if (argument == "--overwrite")
                    options.Overwrite = true;
                else if (argument == "--without-ui")
                    options.WithUserInterface = false;
                else
                    throw new ArgumentException("Unknown argument: " + argument);
            }

            return options;
        }
    }

    internal sealed class ProjectGenerator
    {
        private const string ProjectName = "Model V1.5";
        private const string PlcDeviceName = "PLC_Model_V1_5";
        private const string PlcItemName = "PLC_1";
        private const string PlcType =
            "OrderNumber:6ES7 516-3AP03-0AB0/V4.0";

        private readonly GeneratorOptions _options;
        private readonly string _outputDirectory;
        private string _projectParentDirectory;
        private readonly string _sourcePath;
        private readonly string _logPath;
        private StreamWriter _log;

        public ProjectGenerator(GeneratorOptions options)
        {
            _options = options;
            _outputDirectory = Path.Combine(options.RootDirectory, "output");
            _projectParentDirectory = Path.Combine(_outputDirectory, "TiaProject");
            _sourcePath = Path.Combine(_outputDirectory, "Model_V1_5.scl");
            _logPath = Path.Combine(_outputDirectory, "generation.log");
        }

        public void Run()
        {
            Directory.CreateDirectory(_outputDirectory);
            _log = new StreamWriter(_logPath, false);
            _log.AutoFlush = true;

            try
            {
                ValidateInputs();
                PrepareOutput();

                TiaPortalMode mode = _options.WithUserInterface
                    ? TiaPortalMode.WithUserInterface
                    : TiaPortalMode.WithoutUserInterface;

                Log("Starting TIA Portal V21 in mode: " + mode);
                using (TiaPortal portal = new TiaPortal(mode))
                using (ExclusiveAccess access =
                    portal.ExclusiveAccess("Generating Model V1.5"))
                {
                    Project project = portal.Projects.Create(
                        new DirectoryInfo(_projectParentDirectory), ProjectName);
                    Log("Created project: " + project.Path.FullName);

                    Device plcDevice = project.Devices.CreateWithItem(
                        PlcType, PlcItemName, PlcDeviceName);
                    Log("Created PLCSIM Advanced target: " + PlcType);
                    ConfigureSimulationCpuSecurity(plcDevice);

                    PlcSoftware plcSoftware = FindSoftware<PlcSoftware>(plcDevice);
                    if (plcSoftware == null)
                        throw new InvalidOperationException(
                            "PLC software was not found below the configured CPU.");

                    ImportPlcSource(plcSoftware);
                    CompilerResult plcResult = Compile(plcDevice, "PLC");
                    if (plcResult.ErrorCount > 0)
                        throw new InvalidOperationException(
                            "PLC compilation failed. See generation.log.");

                    Device hmiDevice = CreateUnifiedDevice(portal, project);
                    HmiSoftware hmiSoftware = FindSoftware<HmiSoftware>(hmiDevice);
                    if (hmiSoftware == null)
                        throw new InvalidOperationException(
                            "WinCC Unified software was not found below the HMI device.");

                    BuildHmi(project, hmiSoftware);
                    CompilerResult hmiResult = Compile(hmiDevice, "HMI");
                    if (hmiResult.ErrorCount > 0)
                        throw new InvalidOperationException(
                            "HMI compilation failed. See generation.log.");

                    project.Save();
                    string archiveName = ProjectName + ".zap21";
                    string archivePath = Path.Combine(_outputDirectory, archiveName);
                    if (File.Exists(archivePath))
                        File.Delete(archivePath);
                    project.Archive(
                        new DirectoryInfo(_outputDirectory),
                        archiveName,
                        ProjectArchivationMode.DiscardRestorableDataAndCompressed);
                    Log("Archived project: " + archivePath);

                    WriteVerificationSummary(plcResult, hmiResult, archivePath);
                    project.Close();
                }
            }
            finally
            {
                if (_log != null)
                    _log.Dispose();
            }
        }

        private void ValidateInputs()
        {
            if (!File.Exists(_sourcePath))
                throw new FileNotFoundException(
                    "Build the combined SCL source first.", _sourcePath);
        }

        private void PrepareOutput()
        {
            string projectDirectory =
                Path.Combine(_projectParentDirectory, ProjectName);
            if (Directory.Exists(projectDirectory))
            {
                if (!_options.Overwrite)
                    throw new InvalidOperationException(
                        "The generated project already exists. Use --overwrite.");
                try
                {
                    Directory.Delete(projectDirectory, true);
                }
                catch (IOException exception)
                {
                    _projectParentDirectory = Path.Combine(
                        _outputDirectory,
                        "TiaProject_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    Log("Existing project is still locked; generating in " +
                        _projectParentDirectory + ". " + exception.Message);
                }
            }

            Directory.CreateDirectory(_projectParentDirectory);
        }

        private void ImportPlcSource(PlcSoftware plcSoftware)
        {
            PlcExternalSource source =
                plcSoftware.ExternalSourceGroup.ExternalSources.CreateFromFile(
                    "Model_V1_5.scl", _sourcePath);
            source.GenerateBlocksFromSource(GenerateBlockOption.KeepOnError);
            Log("Imported and generated PLC source: " + _sourcePath);
        }

        private void ConfigureSimulationCpuSecurity(Device plcDevice)
        {
            DeviceItem cpu = plcDevice.DeviceItems
                .FirstOrDefault(item =>
                    item.Classification.HasFlag(DeviceItemClassifications.CPU));
            if (cpu == null)
                throw new InvalidOperationException(
                    "The configured station does not contain a CPU item.");

            PlcMasterSecretConfigurator configurator =
                cpu.GetService<PlcMasterSecretConfigurator>();
            if (configurator != null)
            {
                Log("CPU master-secret state before reset: " +
                    configurator.MasterSecretConfiguration);
                if (configurator.MasterSecretConfiguration ==
                    MasterSecretConfiguration.WithoutPassword)
                {
                    configurator.Protect(ToSecureString(
                        "ModelV15!PlcSim2026"));
                    Log("Configured the documented simulation-only PLC " +
                        "master-secret password.");
                }
            }
        }

        private static SecureString ToSecureString(string value)
        {
            SecureString secure = new SecureString();
            foreach (char character in value)
                secure.AppendChar(character);
            secure.MakeReadOnly();
            return secure;
        }

        private Device CreateUnifiedDevice(TiaPortal portal, Project project)
        {
            List<CatalogEntry> candidates = new List<CatalogEntry>();
            if (!string.IsNullOrWhiteSpace(_options.HmiTypeIdentifier))
            {
                return project.Devices.CreateWithItem(
                    _options.HmiTypeIdentifier, null, null);
            }

            foreach (string query in new[]
            {
                "WinCC Unified PC Runtime",
                "Unified PC",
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
                    Log("Catalog query '" + query + "' failed: " +
                        exception.Message);
                }
            }

            List<CatalogEntry> ordered = candidates
                .Where(IsUnifiedPcCandidate)
                .OrderByDescending(item => IsVersion21(item.Version))
                .ThenByDescending(item =>
                    Contains(item.Description, "Runtime"))
                .ToList();

            Log("Unified catalog candidates: " + ordered.Count);
            foreach (CatalogEntry entry in ordered)
            {
                Log("  " + entry.TypeIdentifier + " | " + entry.TypeName +
                    " | " + entry.Description + " | " + entry.Version);
                try
                {
                    Device device = project.Devices.CreateWithItem(
                        entry.TypeIdentifier, null, null);
                    device.Name = "HMI_Unified_PC";
                    Log("Created WinCC Unified PC device: " +
                        entry.TypeIdentifier);
                    return device;
                }
                catch (Exception exception)
                {
                    Log("  Candidate rejected: " + exception.Message);
                }
            }

            throw new InvalidOperationException(
                "No creatable WinCC Unified PC Runtime V21 catalog entry was found. " +
                "Run again with --hmi-type and a TypeIdentifier shown by TIA Portal.");
        }

        private static bool IsUnifiedPcCandidate(CatalogEntry entry)
        {
            string text = string.Join(" ", new[]
            {
                entry.TypeName,
                entry.Description,
                entry.CatalogPath,
                entry.ArticleNumber,
                entry.TypeIdentifier
            });
            return Contains(text, "Unified") &&
                (Contains(text, "PC") || Contains(text, "Runtime") ||
                 Contains(text, "RT"));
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

        private void BuildHmi(Project project, HmiSoftware hmiSoftware)
        {
            HmiConnection connection = EnsureConnection(hmiSoftware);
            Dictionary<string, HmiTag> tags =
                CreateHmiTags(hmiSoftware, connection);
            CreateDiscreteAlarm(project, hmiSoftware, tags);
            CreateOverviewScreen(project, hmiSoftware, tags);
            CreateAlarmScreen(project, hmiSoftware);
            Log("Created Unified tags, alarm, overview, and diagnostics screens.");
        }

        private HmiConnection EnsureConnection(HmiSoftware software)
        {
            HmiConnection connection =
                software.Connections.Find("PLC_Connection");
            if (connection == null)
                connection = software.Connections.Create("PLC_Connection");

            try
            {
                connection.CommunicationDriver = "SIMATIC S7 1200/1500";
                connection.InitialAddress =
                    "CommunicationInterface = Industrial Ethernet;" +
                    "HostAddress = 192.168.0.1;" +
                    "HostAccessPoint = S7ONLINE;";
            }
            catch (Exception exception)
            {
                Log("Connection properties retained at device defaults: " +
                    exception.Message);
            }
            return connection;
        }

        private Dictionary<string, HmiTag> CreateHmiTags(
            HmiSoftware software, HmiConnection connection)
        {
            Dictionary<string, HmiTag> tags =
                new Dictionary<string, HmiTag>(StringComparer.OrdinalIgnoreCase);

            AddTag(tags, software, connection, "Cmd_Start",
                "DB_PowerFree.Cmd_Start", "bool");
            AddTag(tags, software, connection, "Cmd_Stop",
                "DB_PowerFree.Cmd_Stop", "bool");
            AddTag(tags, software, connection, "Cmd_Reset",
                "DB_PowerFree.Cmd_Reset", "bool");
            AddTag(tags, software, connection, "Cmd_Auto",
                "DB_PowerFree.Cmd_Auto", "bool");
            AddTag(tags, software, connection, "Cmd_Manual",
                "DB_PowerFree.Cmd_Manual", "bool");
            AddTag(tags, software, connection, "Cmd_Step",
                "DB_PowerFree.Cmd_Step", "bool");
            AddTag(tags, software, connection, "Cmd_Acknowledge",
                "DB_PowerFree.Cmd_Acknowledge", "bool");
            AddTag(tags, software, connection, "Status_Running",
                "DB_PowerFree.Status_Running", "bool");
            AddTag(tags, software, connection, "Status_Auto",
                "DB_PowerFree.Status_Auto", "bool");
            AddTag(tags, software, connection, "Status_Manual",
                "DB_PowerFree.Status_Manual", "bool");
            AddTag(tags, software, connection, "Status_Fault",
                "DB_PowerFree.Status_Fault", "bool");
            AddTag(tags, software, connection, "Status_Ready",
                "DB_PowerFree.Status_Ready", "bool");
            AddTag(tags, software, connection, "Status_ActiveProducts",
                "DB_PowerFree.Status_ActiveProducts", "int");
            AddTag(tags, software, connection, "Status_CompletedProducts",
                "DB_PowerFree.Status_CompletedProducts", "dint");

            for (int index = 1; index <= 42; index++)
            {
                string suffix = index.ToString("00", CultureInfo.InvariantCulture);
                AddTag(tags, software, connection,
                    "Segment_" + suffix + "_Occupied",
                    "DB_PowerFree.Segments[" + index + "].Occupied",
                    "bool");
                AddTag(tags, software, connection,
                    "Segment_" + suffix + "_Fault",
                    "DB_PowerFree.Segments[" + index + "].Fault",
                    "bool");
            }

            for (int index = 1; index <= 6; index++)
            {
                string suffix = index.ToString("00", CultureInfo.InvariantCulture);
                AddTag(tags, software, connection,
                    "Switch_" + suffix + "_Position",
                    "DB_PowerFree.Switches[" + index + "].Position",
                    "bool");
                AddTag(tags, software, connection,
                    "Switch_" + suffix + "_Fault",
                    "DB_PowerFree.Switches[" + index + "].Fault",
                    "bool");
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
            try
            {
                tag.Connection = connection.Name;
                tag.PlcTag = plcTag;
            }
            catch (Exception exception)
            {
                Log("External link fallback for tag " + name + ": " +
                    exception.Message);
                tag.Connection = string.Empty;
                tag.DataType = dataType;
            }
            target[name] = tag;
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
            SetText(project, alarm.EventText,
                "Power & Free system fault - check segment and switch indicators");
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
                "Power & Free System â€” 42 Segments & 6 Weichen",
                30, 18, 1420, 52, 30, Color.FromArgb(30, 30, 30));

            AddText(project, screen, "ModeLabel", "MODE / STATUS",
                1490, 20, 300, 28, 16, Color.Black);
            AddLamp(screen, "LampRunning", 1515, 70,
                Color.LimeGreen, tags["Status_Running"].Name);
            AddText(project, screen, "RunningLabel", "RUNNING",
                1545, 58, 120, 26, 14, Color.Black);
            AddLamp(screen, "LampFault", 1670, 70,
                Color.Red, tags["Status_Fault"].Name);
            AddText(project, screen, "FaultLabel", "FAULT",
                1700, 58, 100, 26, 14, Color.Black);

            // Top strip mirrors all 42 segments.
            for (int index = 1; index <= 42; index++)
            {
                int x = 35 + ((index - 1) * 44);
                string suffix = index.ToString("00", CultureInfo.InvariantCulture);
                AddRectangle(screen, "TopSegmentBase_" + suffix,
                    x, 100, 36, 28, Color.LightGray, Color.White, 1);
                HmiRectangle active = AddRectangle(screen,
                    "TopSegmentActive_" + suffix, x, 100, 36, 28,
                    Color.FromArgb(75, 170, 75), Color.White, 1);
                BindVisible(active,
                    tags["Segment_" + suffix + "_Occupied"].Name);
                AddText(project, screen, "TopSegmentText_" + suffix,
                    index.ToString(CultureInfo.InvariantCulture),
                    x + 4, 104, 28, 18, 9, Color.Black);
            }

            int[] pathX =
            {
                90,145,200,260,325,390,455,520,585,650,715,780,
                720,660,600,540,480,420,500,580,660,740,820,900,
                980,1060,1140,1220,1300,1380,1460,1540,1620,1700,
                1760,1760,1700,1620,1540,1460,1380,1300
            };
            int[] pathY =
            {
                520,480,430,380,340,300,300,300,300,340,380,430,
                500,550,600,650,700,760,800,800,800,760,700,640,
                580,520,460,400,340,300,300,340,400,460,
                540,620,700,760,810,840,860,880
            };

            for (int index = 1; index <= 42; index++)
            {
                string suffix = index.ToString("00", CultureInfo.InvariantCulture);
                int x = pathX[index - 1];
                int y = pathY[index - 1];
                AddRectangle(screen, "SegmentBase_" + suffix,
                    x, y, 42, 24, Color.WhiteSmoke, Color.DimGray, 1);
                HmiRectangle occupied = AddRectangle(screen,
                    "SegmentOccupied_" + suffix,
                    x + 2, y + 2, 38, 20,
                    Color.FromArgb(80, 180, 90), Color.Transparent, 0);
                BindVisible(occupied,
                    tags["Segment_" + suffix + "_Occupied"].Name);
                AddText(project, screen, "SegmentLabel_" + suffix, suffix,
                    x + 9, y + 3, 26, 17, 9, Color.Black);
                AddLamp(screen, "SegmentFault_" + suffix,
                    x + 36, y + 1, Color.Red,
                    tags["Segment_" + suffix + "_Fault"].Name, 5);
            }

            int[] switchSegments = { 4, 10, 20, 27, 33, 39 };
            for (int index = 1; index <= 6; index++)
            {
                int segment = switchSegments[index - 1];
                int x = pathX[segment - 1] + 20;
                int y = pathY[segment - 1] - 38;
                AddSwitch(project, screen, tags, index, x, y);
            }

            AddStation(project, screen, "Strahlkabine", 500, 230, 260, 58);
            AddStation(project, screen, "Backen", 410, 620, 150, 58);
            AddStation(project, screen, "FlashOff", 590, 570, 105, 52);
            AddStation(project, screen, "NTO", 705, 530, 82, 52);
            AddStation(project, screen, "KTU", 800, 485, 82, 52);
            AddStation(project, screen, "Multi", 1230, 275, 95, 52);
            AddStation(project, screen, "Muro", 1040, 530, 95, 52);
            AddStation(project, screen, "HTO", 1450, 390, 95, 58);
            AddStation(project, screen, "ARK1", 1715, 430, 100, 52);
            AddStation(project, screen, "ARK2", 1715, 600, 100, 52);

            AddButton(project, screen, "StartButton", "START",
                55, 970, 130, 55, Color.ForestGreen, tags["Cmd_Start"].Name);
            AddButton(project, screen, "StopButton", "STOP",
                200, 970, 130, 55, Color.Firebrick, tags["Cmd_Stop"].Name);
            AddButton(project, screen, "ResetButton", "RESET",
                345, 970, 130, 55, Color.SteelBlue, tags["Cmd_Reset"].Name);
            AddButton(project, screen, "AutoButton", "AUTO",
                505, 970, 130, 55, Color.DarkOrange, tags["Cmd_Auto"].Name);
            AddButton(project, screen, "ManualButton", "MANUAL",
                650, 970, 130, 55, Color.DarkOrange, tags["Cmd_Manual"].Name);
            AddButton(project, screen, "StepButton", "STEP",
                795, 970, 130, 55, Color.SlateGray, tags["Cmd_Step"].Name);
            AddButton(project, screen, "AckButton", "ACK",
                940, 970, 130, 55, Color.MediumPurple,
                tags["Cmd_Acknowledge"].Name);

            HmiButton alarmButton = AddButton(project, screen,
                "AlarmNavigation", "ALARMS / DIAGNOSTICS",
                1500, 970, 340, 55, Color.DimGray, null);
            HmiButtonEventHandler handler =
                alarmButton.EventHandlers.Create(HmiButtonEventType.Tapped);
            handler.Script.ScriptCode =
                "HMIRuntime.UI.SysFct.ChangeScreen(\"Alarms_Diagnostics\", \"\");";
        }

        private void CreateAlarmScreen(Project project, HmiSoftware software)
        {
            HmiScreen screen = software.Screens.Find("Alarms_Diagnostics") ??
                software.Screens.Create("Alarms_Diagnostics");
            screen.Width = 1920;
            screen.Height = 1080;
            screen.BackColor = Color.FromArgb(235, 235, 235);
            AddText(project, screen, "AlarmTitle",
                "Model V1.5 â€” Alarms and Diagnostics",
                35, 20, 1100, 50, 28, Color.Black);

            HmiAlarmControl alarmControl =
                screen.ScreenItems.Create<HmiAlarmControl>("AlarmView");
            alarmControl.Left = 35;
            alarmControl.Top = 100;
            alarmControl.Width = 1850;
            alarmControl.Height = 760;

            AddText(project, screen, "DiagnosticNote",
                "Simulation fault injection: set Sim_FaultSegment (1..42) " +
                "or Sim_FaultSwitch (1..6) in DB_PowerFree.",
                35, 900, 1350, 40, 16, Color.Black);

            HmiButton overviewButton = AddButton(project, screen,
                "OverviewNavigation", "BACK TO OVERVIEW",
                1510, 930, 330, 60, Color.DimGray, null);
            HmiButtonEventHandler handler =
                overviewButton.EventHandlers.Create(HmiButtonEventType.Tapped);
            handler.Script.ScriptCode =
                "HMIRuntime.UI.SysFct.ChangeScreen(\"Overview\", \"\");";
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

        private static void AddStation(
            Project project, HmiScreen screen, string caption,
            int left, int top, uint width, uint height)
        {
            AddRectangle(screen, "Station_" + caption,
                left, top, width, height, Color.WhiteSmoke, Color.IndianRed, 2);
            AddText(project, screen, "StationText_" + caption, caption,
                left + 8, top + 10, width - 16, height - 18,
                14, Color.Black);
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
            body.Radius = 30;
            body.BackColor = Color.Magenta;
            body.BorderColor = Color.DarkMagenta;
            body.BorderWidth = 2;
            AddText(project, screen, "SwitchText_" + suffix,
                "W" + index, centerX - 16, centerY - 11,
                34, 22, 12, Color.White);
            AddLamp(screen, "SwitchPosition_" + suffix,
                centerX + 26, centerY - 32, Color.LimeGreen,
                tags["Switch_" + suffix + "_Position"].Name, 7);
            AddLamp(screen, "SwitchFault_" + suffix,
                centerX + 26, centerY + 10, Color.Red,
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
            item.Text = value;
        }

        private static TSoftware FindSoftware<TSoftware>(HardwareObject root)
            where TSoftware : Software
        {
            Queue<HardwareObject> queue = new Queue<HardwareObject>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                HardwareObject current = queue.Dequeue();
                SoftwareContainer container =
                    current.GetService<SoftwareContainer>();
                if (container != null && container.Software is TSoftware)
                    return (TSoftware)container.Software;
                foreach (DeviceItem child in current.Items)
                    queue.Enqueue(child);
            }
            return null;
        }

        private CompilerResult Compile(HardwareObject hardware, string label)
        {
            ICompilable compiler = hardware.GetService<ICompilable>();
            if (compiler == null)
                throw new InvalidOperationException(
                    label + " compile service is unavailable.");
            CompilerResult result = compiler.Compile();
            Log(label + " compile: " + result.State +
                ", errors=" + result.ErrorCount +
                ", warnings=" + result.WarningCount);
            foreach (CompilerResultMessage message in result.Messages)
                LogCompilerMessage(label, message, 0);
            return result;
        }

        private void LogCompilerMessage(
            string label, CompilerResultMessage message, int depth)
        {
            string indent = new string(' ', depth * 2);
            Log(label + " " + indent + message.State + ": " +
                message.Path + " | " + message.Description);
            foreach (CompilerResultMessage child in message.Messages)
                LogCompilerMessage(label, child, depth + 1);
        }

        private void WriteVerificationSummary(
            CompilerResult plc,
            CompilerResult hmi,
            string archivePath)
        {
            string path = Path.Combine(
                _outputDirectory, "verification-summary.txt");
            File.WriteAllLines(path, new[]
            {
                "Model V1.5 generation verification",
                "Generated: " + DateTime.Now.ToString("O"),
                "PLC compile state: " + plc.State,
                "PLC errors: " + plc.ErrorCount,
                "PLC warnings: " + plc.WarningCount,
                "HMI compile state: " + hmi.State,
                "HMI errors: " + hmi.ErrorCount,
                "HMI warnings: " + hmi.WarningCount,
                "Archive: " + archivePath,
                "Archive exists: " + File.Exists(archivePath)
            });
            Log("Wrote verification summary: " + path);
        }

        private void Log(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + " " + message;
            Console.WriteLine(line);
            _log.WriteLine(line);
        }
    }
}

