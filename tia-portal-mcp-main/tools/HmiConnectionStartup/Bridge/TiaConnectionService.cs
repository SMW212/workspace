using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiConnections;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.OpennessWorker.Openness.Hmi;

namespace HmiConnectionStartupBridge;

internal sealed class TiaConnectionService : IDisposable
{
    private const string HmiName = "HMI_Beschichtung";
    private const string ConnectionName = "HMI_Verbindung_1";

    private TiaPortal? _portal;
    private Project? _project;
    private int? _attachedProcessId;
    private string? _attachedProjectPath;

    public BridgeResponse Execute(BridgeRequest request) =>
        request.Operation switch
        {
            "listPortals" => ListPortals(),
            "read" => Read(request),
            "setFalse" => SetFalse(request),
            _ => BridgeResponse.Fail($"Unbekannte Aktion '{request.Operation}'."),
        };

    private static BridgeResponse ListPortals()
    {
        var portals = new List<PortalTarget>();
        foreach (var process in TiaPortal.GetProcesses())
        {
            var candidate = new PortalTarget { ProcessId = process.Id };
            try
            {
                if (process.Mode != TiaPortalMode.WithUserInterface)
                {
                    continue;
                }

                candidate.ProjectPath = WindowsPath.FullNameOf(process.ProjectPath);
                candidate.ProjectName = candidate.ProjectPath is null
                    ? null
                    : WindowsPath.GetFileNameWithoutExtension(candidate.ProjectPath);
                if (candidate.ProjectPath is null)
                {
                    candidate.Error = "Das offene Projekt konnte nicht ermittelt werden.";
                }
            }
            catch (Exception exception)
            {
                candidate.Error = exception.GetBaseException().Message;
            }

            portals.Add(candidate);
        }

        return new BridgeResponse { Success = true, Portals = portals };
    }

    private BridgeResponse Read(BridgeRequest request)
    {
        var (project, projectPath) = ResolveProject(request);
        var software = HmiSoftwareLocator.FindUnique(project, HmiName).Software;
        var connection = FindConnection(software);

        return new BridgeResponse
        {
            Success = true,
            PortalProcessId = _attachedProcessId,
            ProjectName = WindowsPath.GetFileNameWithoutExtension(projectPath),
            ProjectPath = projectPath,
            HmiName = HmiName,
            ConnectionName = connection.Name,
            DisabledAtStartup = connection.DisabledAtStartup,
        };
    }

    private BridgeResponse SetFalse(BridgeRequest request)
    {
        var (project, projectPath) = ResolveProject(request);
        var software = HmiSoftwareLocator.FindUnique(project, HmiName).Software;
        var connection = FindConnection(software);

        connection.DisabledAtStartup = false;
        project.Save();

        var savedValue = connection.DisabledAtStartup;
        if (savedValue)
        {
            throw new InvalidOperationException(
                "TIA Portal hat nach dem Speichern weiterhin DisabledAtStartup=true gemeldet."
            );
        }

        return new BridgeResponse
        {
            Success = true,
            PortalProcessId = _attachedProcessId,
            ProjectName = WindowsPath.GetFileNameWithoutExtension(projectPath),
            ProjectPath = projectPath,
            HmiName = HmiName,
            ConnectionName = connection.Name,
            DisabledAtStartup = savedValue,
        };
    }

    private (Project Project, string ProjectPath) ResolveProject(BridgeRequest request)
    {
        if (request.PortalProcessId is not > 0)
        {
            throw new ArgumentException("Wähle ein geöffnetes TIA-Portal-Projekt aus.");
        }

        if (string.IsNullOrWhiteSpace(request.ProjectPath))
        {
            throw new ArgumentException("Der Projektpfad fehlt.");
        }

        var requestedPath = WindowsPath.GetFullPath(request.ProjectPath!);
        if (
            _portal is not null
            && (_attachedProcessId != request.PortalProcessId
                || _attachedProjectPath is null
                || !WindowsPath.PathsEqual(_attachedProjectPath, requestedPath))
        )
        {
            Detach();
        }

        if (_portal is null)
        {
            var process = TiaPortal
                .GetProcesses()
                .SingleOrDefault(candidate => candidate.Id == request.PortalProcessId.Value);
            if (process is null)
            {
                throw new InvalidOperationException(
                    $"TIA Portal PID {request.PortalProcessId.Value} ist nicht mehr verfügbar."
                );
            }

            if (process.Mode != TiaPortalMode.WithUserInterface)
            {
                throw new InvalidOperationException(
                    "Es kann nur an ein bereits geöffnetes TIA-Portal-Fenster angehängt werden."
                );
            }

            var advertisedPath = WindowsPath.FullNameOf(process.ProjectPath);
            if (
                advertisedPath is null
                || !WindowsPath.PathsEqual(advertisedPath, requestedPath)
            )
            {
                throw new InvalidOperationException(
                    "Das ausgewählte Projekt stimmt nicht mehr mit dem geöffneten Portal-Projekt überein. Aktualisiere die Liste."
                );
            }

            var attachedPortal = process.Attach();
            if (attachedPortal.GetCurrentProcess().Id != request.PortalProcessId.Value)
            {
                attachedPortal.Dispose();
                throw new InvalidOperationException(
                    "TIA Portal hat eine andere Prozess-ID als ausgewählt zurückgegeben."
                );
            }

            _portal = attachedPortal;
            _attachedProcessId = request.PortalProcessId.Value;
            _attachedProjectPath = requestedPath;
        }

        var matches = _portal
            .Projects.Cast<Project>()
            .Where(project =>
            {
                var path = WindowsPath.FullNameOf(project.Path);
                return path is not null && WindowsPath.PathsEqual(path, requestedPath);
            })
            .Take(2)
            .ToList();

        if (matches.Count != 1)
        {
            throw new InvalidOperationException(
                matches.Count == 0
                    ? "Das ausgewählte Projekt ist im angehängten Portal nicht mehr geöffnet."
                    : "Das ausgewählte Projekt ist im angehängten Portal nicht eindeutig."
            );
        }

        _project = matches[0];
        return (_project, requestedPath);
    }

    private static HmiConnection FindConnection(HmiSoftware software)
    {
        var matches = software
            .Connections.Cast<HmiConnection>()
            .Where(connection =>
                string.Equals(connection.Name, ConnectionName, StringComparison.OrdinalIgnoreCase)
            )
            .Take(2)
            .ToList();

        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new InvalidOperationException(
                $"Die Verbindung '{ConnectionName}' wurde in '{HmiName}' nicht gefunden."
            ),
            _ => throw new InvalidOperationException(
                $"Die Verbindung '{ConnectionName}' ist nicht eindeutig."
            ),
        };
    }

    private void Detach()
    {
        _project = null;
        _attachedProcessId = null;
        _attachedProjectPath = null;
        _portal?.Dispose();
        _portal = null;
    }

    public void Dispose() => Detach();
}
