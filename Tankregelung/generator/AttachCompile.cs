using System;
using System.Collections.Generic;
using System.IO;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HW;

namespace TankregelungGenerator
{
    /// <summary>
    /// Compiles and re-archives a project that is already open in TIA Portal.
    /// This keeps manual UI changes, such as the Unified runtime password that
    /// Openness cannot set, instead of regenerating the project from scratch.
    /// </summary>
    internal sealed class AttachCompile
    {
        private readonly GeneratorOptions _options;
        private readonly string _outputDirectory;
        private StreamWriter _log;

        public AttachCompile(GeneratorOptions options)
        {
            _options = options;
            _outputDirectory = Path.Combine(options.RootDirectory, "output");
        }

        public void Run()
        {
            Directory.CreateDirectory(_outputDirectory);
            string logPath = Path.Combine(_outputDirectory, "attach-compile.log");
            _log = new StreamWriter(logPath, false);
            _log.AutoFlush = true;
            try
            {
                Compile();
            }
            finally
            {
                Log("Log written to " + logPath);
                _log.Dispose();
            }
        }

        private void Compile()
        {
            IList<TiaPortalProcess> processes = TiaPortal.GetProcesses();
            TiaPortalProcess target = null;
            foreach (TiaPortalProcess process in processes)
            {
                if (process.ProjectPath != null)
                    target = process;
            }

            TiaPortal portal;
            TiaPortal ownedPortal = null;
            if (target != null)
            {
                Log("Attaching to pid " + target.Id + " | " + target.ProjectPath.FullName);
                portal = target.Attach();
            }
            else if (!string.IsNullOrEmpty(_options.OpenProjectPath))
            {
                Log("No running instance; opening " + _options.OpenProjectPath);
                ownedPortal = new TiaPortal(TiaPortalMode.WithoutUserInterface);
                portal = ownedPortal;
                portal.Projects.Open(new FileInfo(_options.OpenProjectPath));
            }
            else
            {
                Log("No running TIA Portal instance and no --open path was given.");
                return;
            }

            try
            {
                CompileAndArchive(portal);
            }
            finally
            {
                if (ownedPortal != null)
                    ownedPortal.Dispose();
            }
        }

        private void CompileAndArchive(TiaPortal portal)
        {
            Project project = null;
            foreach (Project candidate in portal.Projects)
                project = candidate;
            if (project == null)
            {
                Log("The instance exposes no project.");
                return;
            }

            Log("Project: " + project.Path.FullName);
            Device plcDevice = FindDevice(project, Program.PlcDeviceName);
            Device hmiDevice = FindDevice(project, Program.HmiDeviceName);

            CompilerResult plcResult = CompileDevice(plcDevice, "PLC");
            if (_options.ForceHmi)
                DirtyHmiSoftware(hmiDevice);
            CompilerResult hmiResult = CompileDevice(hmiDevice, "HMI");

            project.Save();
            Log("Project saved.");

            string archiveName = Program.ProjectName + ".zap21";
            string archivePath = Path.Combine(_outputDirectory, archiveName);
            if (File.Exists(archivePath))
                File.Delete(archivePath);
            project.Archive(
                new DirectoryInfo(_outputDirectory),
                archiveName,
                ProjectArchivationMode.DiscardRestorableDataAndCompressed);
            Log("Archived project: " + archivePath);

            Log("RESULT PLC errors=" +
                (plcResult == null ? "n/a" : plcResult.ErrorCount.ToString()) +
                " warnings=" +
                (plcResult == null ? "n/a" : plcResult.WarningCount.ToString()));
            Log("RESULT HMI errors=" +
                (hmiResult == null ? "n/a" : hmiResult.ErrorCount.ToString()) +
                " warnings=" +
                (hmiResult == null ? "n/a" : hmiResult.WarningCount.ToString()));
        }

        /// <summary>
        /// TIA skips software compilation when nothing changed, and a skipped run
        /// reports zero errors. Rewriting the start screen marks the software as
        /// modified so the compiler actually validates it again.
        /// </summary>
        private void DirtyHmiSoftware(Device hmiDevice)
        {
            if (hmiDevice == null)
                return;

            HmiSoftware software = PlcSetup.FindSoftware<HmiSoftware>(hmiDevice);
            if (software == null || software.RuntimeSettings == null)
            {
                Log("HMI software not reachable; compile stays incremental.");
                return;
            }

            try
            {
                string current = software.RuntimeSettings.StartScreen;
                software.RuntimeSettings.StartScreen = "Alarms";
                software.RuntimeSettings.StartScreen = current;
                Log("HMI software marked as modified; start screen restored to " +
                    current + ".");
            }
            catch (Exception exception)
            {
                Log("Could not mark HMI software as modified: " + exception.Message);
            }
        }

        private Device FindDevice(Project project, string name)
        {
            foreach (Device device in project.Devices)
            {
                if (string.Equals(device.Name, name, StringComparison.OrdinalIgnoreCase))
                    return device;
            }
            Log("Device not found: " + name);
            return null;
        }

        private CompilerResult CompileDevice(Device device, string label)
        {
            if (device == null)
                return null;

            ICompilable compiler = device.GetService<ICompilable>();
            if (compiler == null)
            {
                Log(label + " compile service is unavailable.");
                return null;
            }

            CompilerResult result = compiler.Compile();
            Log(label + " compile: " + result.State +
                ", errors=" + result.ErrorCount +
                ", warnings=" + result.WarningCount);
            foreach (CompilerResultMessage message in result.Messages)
                LogMessage(label, message, 0);
            return result;
        }

        private void LogMessage(string label, CompilerResultMessage message, int depth)
        {
            if (message.State == CompilerResultState.Error ||
                message.State == CompilerResultState.Warning ||
                depth < 2)
            {
                Log(label + " " + new string(' ', depth * 2) + message.State + ": " +
                    message.Path + " | " + message.Description);
            }
            foreach (CompilerResultMessage child in message.Messages)
                LogMessage(label, child, depth + 1);
        }

        private void Log(string message)
        {
            Console.WriteLine(message);
            _log.WriteLine(message);
        }
    }
}
