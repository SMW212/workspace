using System;
using System.Collections.Generic;
using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.Umac;

namespace TankregelungGenerator
{
    internal sealed class PlcSetup
    {
        private readonly Action<string> _log;

        public PlcSetup(Action<string> log)
        {
            _log = log;
        }

        public Device CreatePlc(Project project)
        {
            Device plcDevice = project.Devices.CreateWithItem(
                Program.PlcType, Program.PlcItemName, Program.PlcDeviceName);
            _log("Created PLCSIM Advanced target: " + Program.PlcType);
            return plcDevice;
        }

        public void ConfigureSecurityAndUsers(Project project, Device plcDevice)
        {
            DeviceItem cpu = FindCpu(plcDevice);
            if (cpu == null)
                throw new InvalidOperationException(
                    "The configured station does not contain a CPU item.");

            ConfigureMasterSecret(cpu);
            ConfigureAccessControl(cpu);
            ConfigureUmac(project, cpu);
        }

        public void ImportSource(Device plcDevice, string sourcePath)
        {
            PlcSoftware plcSoftware = FindSoftware<PlcSoftware>(plcDevice);
            if (plcSoftware == null)
                throw new InvalidOperationException(
                    "PLC software was not found below the configured CPU.");

            PlcExternalSource source =
                plcSoftware.ExternalSourceGroup.ExternalSources.CreateFromFile(
                    "Tankregelung.scl", sourcePath);
            try
            {
                source.GenerateBlocksFromSource(GenerateBlockOption.KeepOnError);
            }
            catch (Exception exception)
            {
                _log("GenerateBlocksFromSource failed: " + exception.Message);
                if (exception.InnerException != null)
                    _log("Inner: " + exception.InnerException.Message);
                throw;
            }
            _log("Imported and generated PLC source: " + sourcePath);
        }

        /// <summary>
        /// The Unified PC station ships without a network card, so the HMI
        /// connection has no local address to bind to. Plugging the "IE General"
        /// card gives the station an Ethernet node on the PROFINET subnet.
        /// </summary>
        public void PlugUnifiedEthernetCard(Device hmiDevice)
        {
            if (FindEthernetNode(hmiDevice) != null)
            {
                _log("Unified PC already provides an Ethernet node.");
                return;
            }

            DeviceItem rack = FindPcRack(hmiDevice);
            if (rack == null)
            {
                _log("Unified PC rack was not found; no Ethernet card is plugged.");
                return;
            }

            foreach (string typeIdentifier in UnifiedEthernetCardTypes)
            {
                try
                {
                    if (!rack.CanPlugNew(typeIdentifier, "IE_Allgemein_1", 2))
                    {
                        _log("Ethernet card candidate not pluggable: " + typeIdentifier);
                        continue;
                    }

                    rack.PlugNew(typeIdentifier, "IE_Allgemein_1", 2);
                    _log("Plugged Unified Ethernet card: " + typeIdentifier);
                    return;
                }
                catch (Exception exception)
                {
                    _log("Ethernet card candidate rejected: " + typeIdentifier +
                        " | " + exception.Message);
                }
            }

            _log("No IE General card could be plugged into the Unified PC station.");
        }

        private static readonly string[] UnifiedEthernetCardTypes =
        {
            "OrderNumber:IE_CP/SW V8.2 ...",
            "OrderNumber:IE_CP/SW V8.2",
            "OrderNumber:IE_CP"
        };

        private DeviceItem FindPcRack(Device hmiDevice)
        {
            Queue<HardwareObject> queue = new Queue<HardwareObject>();
            queue.Enqueue(hmiDevice);
            while (queue.Count > 0)
            {
                HardwareObject current = queue.Dequeue();
                DeviceItem item = current as DeviceItem;
                if (item != null &&
                    item.TypeIdentifier == "System:Rack.PC")
                    return item;
                foreach (DeviceItem child in current.DeviceItems)
                    queue.Enqueue(child);
            }
            return null;
        }

        public void ConnectProfinet(Project project, Device plcDevice, Device hmiDevice)
        {
            Node plcNode = FindEthernetNode(plcDevice);
            Node hmiNode = FindEthernetNode(hmiDevice);
            if (plcNode == null)
                throw new InvalidOperationException(
                    "No Ethernet node was found on the PLC.");

            Subnet subnet = plcNode.CreateAndConnectToSubnet(Program.SubnetName);
            TrySetAddress(plcNode, Program.PlcIp);
            if (hmiNode != null)
            {
                hmiNode.ConnectToSubnet(subnet);
                TrySetAddress(hmiNode, Program.HmiIp);
                _log("Connected PLC and Unified PC on subnet " + Program.SubnetName);
            }
            else
            {
                _log("Unified PC has no Ethernet node; HMI uses the PLC IP " +
                    Program.PlcIp + " without a subnet connection.");
            }
        }

        private void ConfigureMasterSecret(DeviceItem cpu)
        {
            PlcMasterSecretConfigurator configurator =
                cpu.GetService<PlcMasterSecretConfigurator>();
            if (configurator == null)
                return;

            _log("CPU master-secret state before protect: " +
                configurator.MasterSecretConfiguration);
            if (configurator.MasterSecretConfiguration ==
                MasterSecretConfiguration.WithoutPassword)
            {
                configurator.Protect(Program.ToSecureString(Program.PlcMasterSecret));
                _log("Configured the documented simulation-only PLC master secret.");
            }
        }

        private void ConfigureAccessControl(DeviceItem cpu)
        {
            PlcAccessControlConfigurationProvider provider =
                cpu.GetService<PlcAccessControlConfigurationProvider>();
            if (provider == null)
                return;

            try
            {
                provider.PlcAccessControlConfiguration =
                    PlcAccessControlConfiguration.EnabledWithAccessControl;
                _log("PLC access control: " + provider.PlcAccessControlConfiguration);
            }
            catch (Exception exception)
            {
                _log("Access-control configuration retained at device default: " +
                    exception.Message);
            }
        }

        private void ConfigureUmac(Project project, DeviceItem cpu)
        {
            UmacConfigurator umac = project.GetService<UmacConfigurator>();
            if (umac == null)
                throw new InvalidOperationException(
                    "UMAC configurator is not available on the TIA project.");

            foreach (SystemRole role in umac.SystemRoles)
                _log("System role: " + role.Name);

            ProjectUser user = umac.ProjectUsers.Find(Program.DemoUserName) ??
                umac.ProjectUsers.Create(
                    Program.DemoUserName,
                    Program.ToSecureString(Program.DemoUserPassword));
            if (!user.IsActive)
            {
                try
                {
                    user.Activate();
                }
                catch (Exception exception)
                {
                    _log("UMAC user activate skipped: " + exception.Message);
                }
            }
            _log("UMAC project user: " + Program.DemoUserName);

            AssignSystemRoles(umac, user);
            AssignFullAccessRight(umac, user, cpu);
        }

        private void AssignSystemRoles(UmacConfigurator umac, ProjectUser user)
        {
            string[] preferred =
            {
                "PLC administrator",
                "PLC F administrator",
                "HMI Administrator"
            };

            bool assigned = false;
            foreach (SystemRole role in umac.SystemRoles)
            {
                for (int index = 0; index < preferred.Length; index++)
                {
                    if (string.Equals(role.Name, preferred[index],
                        StringComparison.OrdinalIgnoreCase))
                    {
                        TryAddRole(user, role, role.Name);
                        assigned = true;
                    }
                }
            }

            if (!assigned)
            {
                foreach (SystemRole role in umac.SystemRoles)
                {
                    if (Contains(role.Name, "PLC") && Contains(role.Name, "admin"))
                        TryAddRole(user, role, role.Name);
                }
            }
        }

        private void AssignFullAccessRight(
            UmacConfigurator umac, ProjectUser user, DeviceItem cpu)
        {
            UmacDevice umacDevice = cpu.GetService<UmacDevice>();
            if (umacDevice == null)
            {
                Device plcDevice = cpu.Parent as Device;
                if (plcDevice != null)
                    umacDevice = plcDevice.GetService<UmacDevice>();
            }

            if (umacDevice == null)
            {
                _log("UMAC device service was not found on the CPU.");
                return;
            }

            _log("UMAC device rights: " +
                umacDevice.AvailableDeviceFunctionRights.Count);
            DeviceFunctionRight fullAccess = null;
            foreach (DeviceFunctionRight right in umacDevice.AvailableDeviceFunctionRights)
            {
                _log("  Right: " + right.Name + " | " + right.Identifier);
                if (Contains(right.Name, "Full") || Contains(right.Identifier, "Full") ||
                    Contains(right.Name, "Voll"))
                    fullAccess = right;
            }

            if (fullAccess == null)
            {
                _log("No Full access device function right was published yet.");
                return;
            }

            CustomRole custom = umac.CustomRoles.Find("DemoPlcFullAccess") ??
                umac.CustomRoles.Create(
                    "DemoPlcFullAccess",
                    "Simulation PLC Full access");
            custom.AssignDeviceFunctionRight(umacDevice, fullAccess);
            TryAddRole(user, custom, custom.Name);
        }

        private void TryAddRole(ProjectUser user, Role role, string label)
        {
            try
            {
                if (!user.Roles.Contains(role))
                    user.Roles.Add(role);
                _log("Assigned UMAC role: " + label);
            }
            catch (Exception exception)
            {
                _log("Could not assign UMAC role '" + label + "': " +
                    exception.Message);
            }
        }

        private static DeviceItem FindCpu(Device device)
        {
            Queue<DeviceItem> queue = new Queue<DeviceItem>();
            foreach (DeviceItem item in device.DeviceItems)
                queue.Enqueue(item);

            while (queue.Count > 0)
            {
                DeviceItem current = queue.Dequeue();
                if (current.Classification.HasFlag(DeviceItemClassifications.CPU))
                    return current;
                foreach (DeviceItem child in current.Items)
                    queue.Enqueue(child);
            }
            return null;
        }

        private Node FindEthernetNode(HardwareObject root)
        {
            Queue<HardwareObject> queue = new Queue<HardwareObject>();
            queue.Enqueue(root);
            Node fallback = null;
            while (queue.Count > 0)
            {
                HardwareObject current = queue.Dequeue();
                NetworkInterface network = current.GetService<NetworkInterface>();
                if (network != null)
                {
                    _log("Network interface on " + current.Name +
                        " type=" + network.InterfaceType +
                        " nodes=" + network.Nodes.Count);
                    if (network.Nodes.Count > 0)
                    {
                        Node node = network.Nodes[0];
                        if (network.InterfaceType.ToString().IndexOf(
                                "Ethernet", StringComparison.OrdinalIgnoreCase) >= 0)
                            return node;
                        if (fallback == null)
                            fallback = node;
                    }
                }

                foreach (DeviceItem child in current.DeviceItems)
                    queue.Enqueue(child);
                foreach (DeviceItem child in current.Items)
                {
                    if (!queue.Contains(child))
                        queue.Enqueue(child);
                }
            }
            return fallback;
        }

        private void TrySetAddress(Node node, string address)
        {
            try
            {
                node.SetAttribute("Address", address);
                _log("Set node address " + address);
            }
            catch (Exception exception)
            {
                _log("Node address retained at default (" + address + "): " +
                    exception.Message);
            }
        }

        public static TSoftware FindSoftware<TSoftware>(HardwareObject root)
            where TSoftware : Software
        {
            Queue<HardwareObject> queue = new Queue<HardwareObject>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                HardwareObject current = queue.Dequeue();
                SoftwareContainer container = current.GetService<SoftwareContainer>();
                if (container != null && container.Software is TSoftware)
                    return (TSoftware)container.Software;

                DeviceItem item = current as DeviceItem;
                if (item != null)
                {
                    foreach (DeviceItem child in item.Items)
                        queue.Enqueue(child);
                    continue;
                }

                Device device = current as Device;
                if (device != null)
                {
                    foreach (DeviceItem child in device.DeviceItems)
                        queue.Enqueue(child);
                }
            }
            return null;
        }

        private static bool Contains(string value, string search)
        {
            return value != null &&
                value.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
