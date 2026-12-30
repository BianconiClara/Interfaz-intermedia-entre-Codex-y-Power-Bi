using PowerBI.IA.Services;

namespace PowerBI.IA.UI;

public sealed partial class MainForm
{
    private void Configuration()
    {
        var page = Page("Configuración", "Prepará tu equipo y conectá tu cuenta sin buscar archivos ni rutas de programas.");
        page.Controls.Add(Theme.Text(settings.SetupComplete ? "Tu equipo ya está configurado" : "Vamos a preparar tu equipo", 18, true));
        page.Controls.Add(Theme.Text("El asistente busca las herramientas, instala las que faltan y prepara la base de tus informes. Después conectás tu cuenta ChatGPT y elegís dónde guardar tu trabajo."));
        page.Controls.Add(Theme.Button(settings.SetupComplete ? "Revisar mi equipo" : "Preparar mi equipo", async (_, _) => await SetupAsync(), true));
        page.Controls.Add(Theme.Text("Tus informes se guardan en:", 11, true));
        page.Controls.Add(Theme.Text(settings.ClientsFolder));
        page.Controls.Add(Theme.Row(Theme.Button("Abrir mis informes", (_, _) => Guard(() => EnvironmentChecker.OpenFolder(settings.ClientsFolder))),
            Theme.Button("Ver conexión de Power BI", (_, _) => DesktopIntegrationPage())));
        page.Controls.Add(Theme.Text("Para soporte técnico", 12, true));
        page.Controls.Add(Theme.Row(Theme.Button("Configuración avanzada", (_, _) => AdvancedConfiguration()),
            Theme.Button("Verificar sistema", async (_, _) => await CheckSystemAsync(true))));
    }
}
