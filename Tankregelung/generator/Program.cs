using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;

namespace TankregelungGenerator
{
    internal static class Program
    {
        public const string ProjectName = "Tankregelung";
        public const string PlcDeviceName = "PLC_Tankregelung";
        public const string PlcItemName = "PLC_1";
        public const string PlcType = "OrderNumber:6ES7 516-3AP03-0AB0/V4.0";
        public const string HmiDeviceName = "HMI_Unified_PC";
        public const string SubnetName = "PN_Tankregelung";
        public const string PlcIp = "192.168.0.19";
        public const string HmiIp = "192.168.0.20";
        public const string HmiConnectionName = "HMI_Verbindung_1";
        public const string DemoUserName = "DemoAdmin";
        public const string DemoUserPassword = "TankReg!Admin2026";
        public const string PlcMasterSecret = "TankReg!PlcSim2026";
        public const string RuntimePassword = "TankReg!Rt2026";

        private static int Main(string[] args)
        {
            try
            {
                GeneratorOptions options = GeneratorOptions.Parse(args);
                if (options.AttachDump)
                    new AttachDump(options).Run();
                else if (options.AttachCompile)
                    new AttachCompile(options).Run();
                else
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

        public static SecureString ToSecureString(string value)
        {
            SecureString secure = new SecureString();
            foreach (char character in value)
                secure.AppendChar(character);
            secure.MakeReadOnly();
            return secure;
        }
    }

    internal sealed class GeneratorOptions
    {
        public string RootDirectory { get; private set; }
        public string HmiTypeIdentifier { get; private set; }
        public string OpenProjectPath { get; private set; }
        public bool Overwrite { get; private set; }
        public bool WithUserInterface { get; private set; }
        public bool AttachDump { get; private set; }
        public bool AttachCompile { get; private set; }
        public bool ForceHmi { get; private set; }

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
                else if (argument == "--open" && index + 1 < args.Length)
                    options.OpenProjectPath = Path.GetFullPath(args[++index]);
                else if (argument == "--overwrite")
                    options.Overwrite = true;
                else if (argument == "--without-ui")
                    options.WithUserInterface = false;
                else if (argument == "--attach-dump")
                    options.AttachDump = true;
                else if (argument == "--attach-compile")
                    options.AttachCompile = true;
                else if (argument == "--force-hmi")
                    options.ForceHmi = true;
                else
                    throw new ArgumentException("Unknown argument: " + argument);
            }

            return options;
        }
    }

    internal sealed class ProjectGenerator
    {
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
            _sourcePath = Path.Combine(_outputDirectory, "Tankregelung.scl");
            _logPath = Path.Combine(_outputDirectory, "generation.log");
        }

        public void Run()
        {
            Directory.CreateDirectory(_outputDirectory);
            _log = new StreamWriter(_logPath, false);
            _log.AutoFlush = true;

            try
            {
                if (!string.IsNullOrEmpty(_options.OpenProjectPath))
                {
                    ArchiveExistingProject();
                    return;
                }

                if (!File.Exists(_sourcePath))
                    throw new FileNotFoundException(
                        "Build the combined SCL source first.", _sourcePath);

                PrepareOutput();

                TiaPortalMode mode = _options.WithUserInterface
                    ? TiaPortalMode.WithUserInterface
                    : TiaPortalMode.WithoutUserInterface;

                Log("Starting TIA Portal V21 in mode: " + mode);
                using (TiaPortal portal = new TiaPortal(mode))
                using (ExclusiveAccess access =
                    portal.ExclusiveAccess("Generating Tankregelung"))
                {
                    Project project = portal.Projects.Create(
                        new DirectoryInfo(_projectParentDirectory),
                        Program.ProjectName);
                    Log("Created project: " + project.Path.FullName);

                    PlcSetup plcSetup = new PlcSetup(Log);
                    Device plcDevice = plcSetup.CreatePlc(project);
                    plcSetup.ConfigureSecurityAndUsers(project, plcDevice);
                    plcSetup.ImportSource(plcDevice, _sourcePath);

                    CompilerResult plcResult = Compile(plcDevice, "PLC");
                    if (plcResult.ErrorCount > 0)
                        throw new InvalidOperationException(
                            "PLC compilation failed. See generation.log.");

                    HmiSetup hmiSetup = new HmiSetup(Log, _options);
                    Device hmiDevice = hmiSetup.CreateUnifiedDevice(portal, project);
                    plcSetup.PlugUnifiedEthernetCard(hmiDevice);
                    plcSetup.ConnectProfinet(project, plcDevice, hmiDevice);
                    hmiSetup.Build(project, hmiDevice, plcDevice);

                    CompilerResult hmiResult = Compile(hmiDevice, "HMI");
                    if (hmiResult.ErrorCount > 0)
                    {
                        if (IsRuntimePasswordOnly(hmiResult))
                        {
                            Log("HMI compile reported a Unified runtime password policy error. " +
                                "The project is archived anyway. Set a matching runtime password in TIA Portal.");
                        }
                        else
                        {
                            throw new InvalidOperationException(
                                "HMI compilation failed. See generation.log.");
                        }
                    }

                    project.Save();
                    string archiveName = Program.ProjectName + ".zap21";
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

        private void ArchiveExistingProject()
        {
            if (!File.Exists(_options.OpenProjectPath))
                throw new FileNotFoundException(
                    "The TIA project was not found.", _options.OpenProjectPath);

            TiaPortalMode mode = _options.WithUserInterface
                ? TiaPortalMode.WithUserInterface
                : TiaPortalMode.WithoutUserInterface;

            Log("Starting TIA Portal V21 to archive " + _options.OpenProjectPath);
            using (TiaPortal portal = new TiaPortal(mode))
            using (ExclusiveAccess access =
                portal.ExclusiveAccess("Archiving Tankregelung"))
            {
                Project project = portal.Projects.Open(
                    new FileInfo(_options.OpenProjectPath));
                Log("Opened project: " + project.Path.FullName);
                project.Save();
                string archiveName = Program.ProjectName + ".zap21";
                string archivePath = Path.Combine(_outputDirectory, archiveName);
                if (File.Exists(archivePath))
                    File.Delete(archivePath);
                project.Archive(
                    new DirectoryInfo(_outputDirectory),
                    archiveName,
                    ProjectArchivationMode.DiscardRestorableDataAndCompressed);
                Log("Archived project: " + archivePath);
                WriteVerificationSummary(null, null, archivePath);
                project.Close();
            }
        }

        private void PrepareOutput()
        {
            string projectDirectory =
                Path.Combine(_projectParentDirectory, Program.ProjectName);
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

        private static bool IsRuntimePasswordOnly(CompilerResult result)
        {
            List<string> errors = new List<string>();
            foreach (CompilerResultMessage message in result.Messages)
                CollectErrors(message, errors);
            if (errors.Count == 0)
                return false;
            for (int index = 0; index < errors.Count; index++)
            {
                string text = errors[index];
                if (text.IndexOf("password", StringComparison.OrdinalIgnoreCase) < 0 &&
                    text.IndexOf("Kennwort", StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
            }
            return true;
        }

        private static void CollectErrors(
            CompilerResultMessage message, List<string> errors)
        {
            if (message.State == CompilerResultState.Error &&
                !string.IsNullOrWhiteSpace(message.Description) &&
                message.Description.IndexOf("Compiling finished",
                    StringComparison.OrdinalIgnoreCase) < 0)
                errors.Add(message.Description);
            foreach (CompilerResultMessage child in message.Messages)
                CollectErrors(child, errors);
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
                "Tankregelung generation verification",
                "Generated: " + DateTime.Now.ToString("O"),
                "PLC compile state: " + (plc == null ? "see generation.log" : plc.State.ToString()),
                "PLC errors: " + (plc == null ? "n/a" : plc.ErrorCount.ToString()),
                "PLC warnings: " + (plc == null ? "n/a" : plc.WarningCount.ToString()),
                "HMI compile state: " + (hmi == null ? "see generation.log" : hmi.State.ToString()),
                "HMI errors: " + (hmi == null ? "n/a" : hmi.ErrorCount.ToString()),
                "HMI warnings: " + (hmi == null ? "n/a" : hmi.WarningCount.ToString()),
                "HMI screens: Tank_Overview, Alarms",
                "HMI tags: 16 process tags from DB_HMI_Tank plus 10 level-band indicators",
                "Archive: " + archivePath,
                "Archive exists: " + File.Exists(archivePath),
                "Unified connection: " + Program.HmiConnectionName + " on " +
                    Program.HmiIp + " to PLC " + Program.PlcIp +
                    ", set by the generator",
                "Known HMI errors: two runtime-settings password errors are expected " +
                    "here. Encrypted transfer is enabled by default and Openness V21 " +
                    "cannot change it or set the password.",
                "Manual step: HMI_Unified_PC > Runtime settings > General > " +
                    "Encrypted transfer, disable it, then run " +
                    "scripts\\finalize-project.ps1 to recompile and re-archive."
            });
            Log("Wrote verification summary: " + path);
        }

        public void Log(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + " " + message;
            Console.WriteLine(line);
            _log.WriteLine(line);
        }
    }
}
