using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

public sealed record PowerBiIntegrationResult(bool Success, string Summary, string Details);

/// <summary>Local preflight only. Opening Desktop is not proof of refresh, DAX or visual correctness.</summary>
public sealed class PowerBiIntegrationService
{
    public Task<PowerBiIntegrationResult> VerifyAsync(Client client, Settings settings, IProgress<string> progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        SafeFiles.NoLink(client.ProjectPath);
        if (!File.Exists(client.ProjectPath)) throw new IOException("No encontramos el informe. Volvé a elegirlo desde Mis clientes.");
        if (Path.GetExtension(client.ProjectPath).Equals(".pbip", StringComparison.OrdinalIgnoreCase)) ProjectService.Validate(client);
        progress.Report("Abriendo el informe en Power BI…");
        ct.ThrowIfCancellationRequested();
        EnvironmentChecker.OpenPowerBi(client, settings);
        return Task.FromResult(new PowerBiIntegrationResult(false,
            "El archivo existe y se solicitó abrirlo en Power BI. La actualización y la revisión siguen pendientes.",
            "Esta instalación no dispone de un servicio de conexión con el modelo abierto. En Power BI, pulsá Actualizar y revisá los cálculos y las páginas antes de entregar el informe. No se verificaron la carga de datos, DAX ni la apariencia visual."));
    }
}
