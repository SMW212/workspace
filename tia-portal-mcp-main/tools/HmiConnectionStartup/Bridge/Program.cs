using System.Web.Script.Serialization;
using TiaMcpServer.OpennessWorker.Openness.Infrastructure;

namespace HmiConnectionStartupBridge;

internal static class Program
{
    private static readonly JavaScriptSerializer Json = new()
    {
        MaxJsonLength = 1024 * 1024,
        RecursionLimit = 32,
    };

    private static int Main()
    {
        AssemblyResolver.Register();
        using var service = new TiaConnectionService();

        string? line;
        while ((line = Console.ReadLine()) is not null)
        {
            BridgeResponse response;
            try
            {
                var request = Json.Deserialize<BridgeRequest>(line);
                response = request is null
                    ? BridgeResponse.Fail("Leere Anfrage.")
                    : service.Execute(request);
            }
            catch (Exception exception)
            {
                response = BridgeResponse.Fail(exception.GetBaseException().Message);
            }

            Console.WriteLine(Json.Serialize(response));
            Console.Out.Flush();
        }

        return 0;
    }
}

internal sealed class BridgeRequest
{
    public string Operation { get; set; } = string.Empty;
    public int? PortalProcessId { get; set; }
    public string? ProjectPath { get; set; }
}

internal sealed class BridgeResponse
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public List<PortalTarget> Portals { get; set; } = new();
    public int? PortalProcessId { get; set; }
    public string? ProjectName { get; set; }
    public string? ProjectPath { get; set; }
    public string? HmiName { get; set; }
    public string? ConnectionName { get; set; }
    public bool? DisabledAtStartup { get; set; }

    public static BridgeResponse Fail(string error) => new() { Success = false, Error = error };
}

internal sealed class PortalTarget
{
    public int ProcessId { get; set; }
    public string? ProjectName { get; set; }
    public string? ProjectPath { get; set; }
    public string? Error { get; set; }
}
