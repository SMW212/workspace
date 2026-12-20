using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiConnections;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;

namespace TankregelungGenerator
{
    /// <summary>
    /// Read-only inspection of a project that is already open in TIA Portal.
    /// Nothing is modified or saved, so manual UI changes stay untouched.
    /// </summary>
    internal sealed class AttachDump
    {
        private static readonly Regex InterestingAttribute = new Regex(
            "secure|encrypt|verschl|tls|certificat|zertifikat|password|kennwort|" +
            "confirm|address|adresse|communication|kommunikation|transfer",
            RegexOptions.IgnoreCase);

        private readonly GeneratorOptions _options;
        private StreamWriter _log;

        public AttachDump(GeneratorOptions options)
        {
            _options = options;
        }

        public void Run()
        {
            string outputDirectory = Path.Combine(_options.RootDirectory, "output");
            Directory.CreateDirectory(outputDirectory);
            string logPath = Path.Combine(outputDirectory, "attach-dump.log");

            _log = new StreamWriter(logPath, false);
            _log.AutoFlush = true;
            try
            {
                DumpRunningInstances();
            }
            finally
            {
                Log("Dump written to " + logPath);
                _log.Dispose();
            }
        }

        private void DumpRunningInstances()
        {
            IList<TiaPortalProcess> processes = TiaPortal.GetProcesses();
            Log("Running TIA Portal processes: " + processes.Count);
            foreach (TiaPortalProcess process in processes)
            {
                Log("  pid=" + process.Id + " mode=" + process.Mode + " project=" +
                    (process.ProjectPath == null ? "<none>" : process.ProjectPath.FullName));
            }

            TiaPortalProcess target = null;
            foreach (TiaPortalProcess process in processes)
            {
                if (process.ProjectPath != null)
                    target = process;
            }

            if (target == null)
            {
                Log("No running TIA Portal instance with an open project was found.");
                DumpProjectFromDisk();
                return;
            }

            Log("Attaching to pid " + target.Id);
            TiaPortal portal = target.Attach();
            foreach (Project project in portal.Projects)
            {
                Log("Project: " + project.Path.FullName);
                foreach (Device device in project.Devices)
                    DumpDevice(device);
                DumpHmiConnections(project);
            }
        }

        /// <summary>
        /// Falls back to the saved project so manual UI changes can still be read
        /// after TIA Portal was closed. The project is never saved here.
        /// </summary>
        private void DumpProjectFromDisk()
        {
            if (string.IsNullOrEmpty(_options.OpenProjectPath))
            {
                Log("Pass --open <project.ap21> to dump a saved project instead.");
                return;
            }

            if (!File.Exists(_options.OpenProjectPath))
            {
                Log("Project file not found: " + _options.OpenProjectPath);
                return;
            }

            Log("Opening saved project read-only: " + _options.OpenProjectPath);
            using (TiaPortal portal = new TiaPortal(TiaPortalMode.WithoutUserInterface))
            {
                Project project = portal.Projects.Open(
                    new FileInfo(_options.OpenProjectPath));
                Log("Project: " + project.Path.FullName);
                foreach (Device device in project.Devices)
                    DumpDevice(device);
                DumpHmiConnections(project);
                project.Close();
            }
        }

        private void DumpDevice(Device device)
        {
            Log("");
            Log("DEVICE " + device.Name + " | " + device.TypeIdentifier);
            Queue<HardwareObject> queue = new Queue<HardwareObject>();
            queue.Enqueue(device);
            while (queue.Count > 0)
            {
                HardwareObject current = queue.Dequeue();
                DeviceItem item = current as DeviceItem;
                Log("  ITEM " + current.Name +
                    " | type=" + (item == null ? "-" : item.TypeIdentifier) +
                    " | slot=" + (item == null ? "-" : item.PositionNumber.ToString()));
                DumpNetworkInterface(current);
                DumpAllAttributes(current, "    ");
                foreach (DeviceItem child in current.DeviceItems)
                    queue.Enqueue(child);
            }
        }

        private void DumpNetworkInterface(HardwareObject hardware)
        {
            NetworkInterface netInterface = hardware.GetService<NetworkInterface>();
            if (netInterface == null)
                return;

            Log("    NETWORK type=" + netInterface.InterfaceType +
                " nodes=" + netInterface.Nodes.Count);
            foreach (Node node in netInterface.Nodes)
            {
                string address = ReadAttribute(node, "Address");
                Log("      NODE " + node.Name + " | address=" + address +
                    " | subnet=" +
                    (node.ConnectedSubnet == null ? "<none>" : node.ConnectedSubnet.Name));
                DumpInterestingAttributes(node, "        ");
            }
        }

        private void DumpHmiConnections(Project project)
        {
            foreach (Device device in project.Devices)
            {
                HmiSoftware software = PlcSetup.FindSoftware<HmiSoftware>(device);
                if (software == null)
                    continue;

                Log("");
                Log("HMI SOFTWARE on " + device.Name +
                    " | connections=" + software.Connections.Count);
                DumpAllAttributes(software, "  SW ");
                DumpNested(software.RuntimeSettings, "  RTS", 0);
                foreach (HmiConnection connection in software.Connections)
                {
                    Log("  CONNECTION " + connection.Name);
                    Log("    driver=" + connection.CommunicationDriver);
                    Log("    partner=" + connection.Partner);
                    Log("    station=" + connection.Station);
                    Log("    node=" + connection.Node);
                    Log("    initialAddress=" + connection.InitialAddress);
                    Log("    disabledAtStartup=" + connection.DisabledAtStartup);
                    Log("    driverProperties=" + connection.DriverProperties.Count);
                    foreach (DriverProperty property in connection.DriverProperties)
                    {
                        Log("      " + property.PropertyName + " = " + property.Value +
                            " | info=" + property.Info);
                    }
                }
            }
        }

        /// <summary>
        /// Walks nested settings objects, which is where WinCC Unified hides most
        /// of its runtime configuration.
        /// </summary>
        private void DumpNested(IEngineeringObject target, string prefix, int depth)
        {
            if (target == null || depth > 3)
                return;

            Log(prefix + " OBJECT " + target.GetType().Name);
            IList<EngineeringAttributeInfo> infos;
            try
            {
                infos = target.GetAttributeInfos();
            }
            catch (Exception exception)
            {
                Log(prefix + " attribute list failed: " + exception.Message);
                return;
            }

            foreach (EngineeringAttributeInfo info in infos)
            {
                string name = info.Name ?? string.Empty;
                object value = null;
                try
                {
                    value = target.GetAttribute(name);
                }
                catch (Exception exception)
                {
                    Log(prefix + "   " + name + " = <unreadable: " +
                        exception.Message + ">");
                    continue;
                }

                Log(prefix + "   " + name + " = " +
                    (value == null ? "<null>" : value.ToString()) +
                    " | access=" + info.AccessMode);

                IEngineeringObject child = value as IEngineeringObject;
                if (child != null)
                    DumpNested(child, prefix + ">" + name, depth + 1);
            }
        }

        private void DumpAllAttributes(IEngineeringObject target, string indent)
        {
            IList<EngineeringAttributeInfo> infos;
            try
            {
                infos = target.GetAttributeInfos();
            }
            catch (Exception exception)
            {
                Log(indent + "attribute list failed: " + exception.Message);
                return;
            }

            Log(indent + "ALL ATTRIBUTES (" + infos.Count + ")");
            foreach (EngineeringAttributeInfo info in infos)
            {
                string name = info.Name ?? string.Empty;
                List<string> supported = new List<string>();
                try
                {
                    foreach (Type type in info.SupportedTypes)
                        supported.Add(type.Name);
                }
                catch (Exception exception)
                {
                    supported.Add("<" + exception.Message + ">");
                }

                Log(indent + "  " + name + " = " + ReadAttribute(target, name) +
                    " | access=" + info.AccessMode +
                    " | types=" + string.Join(",", supported.ToArray()));
            }
        }

        private void DumpInterestingAttributes(IEngineeringObject target, string indent)
        {
            IList<EngineeringAttributeInfo> infos;
            try
            {
                infos = target.GetAttributeInfos();
            }
            catch (Exception exception)
            {
                Log(indent + "attribute list failed: " + exception.Message);
                return;
            }

            foreach (EngineeringAttributeInfo info in infos)
            {
                string name = info.Name ?? string.Empty;
                if (!InterestingAttribute.IsMatch(name))
                    continue;
                Log(indent + name + " = " + ReadAttribute(target, name) +
                    " | access=" + info.AccessMode);
            }
        }

        private static string ReadAttribute(IEngineeringObject target, string name)
        {
            try
            {
                object value = target.GetAttribute(name);
                return value == null ? "<null>" : value.ToString();
            }
            catch (Exception exception)
            {
                return "<unreadable: " + exception.Message + ">";
            }
        }

        private void Log(string message)
        {
            Console.WriteLine(message);
            _log.WriteLine(message);
        }
    }
}
