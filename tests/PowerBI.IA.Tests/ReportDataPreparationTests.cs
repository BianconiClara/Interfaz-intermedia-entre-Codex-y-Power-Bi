using PowerBI.IA.Models;
using PowerBI.IA.Services;

internal static class ReportDataPreparationTests
{
    private static readonly IProgress<string> Progress = new SilentProgress();
    private sealed class SilentProgress : IProgress<string> { public void Report(string value) { } }
    private static (Client Client, ExcelReportJob Job, Settings Settings, string Root) Fixture()
    {
        var root = Path.Combine(Path.GetTempPath(), "PowerBI_Data_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Informe", "Base.Report")); Directory.CreateDirectory(Path.Combine(root, "Informe", "Base.SemanticModel", "definition"));
        var pbip = Path.Combine(root, "Informe", "Base.pbip");
        File.WriteAllText(pbip, "{\"artifacts\":[{\"report\":{\"path\":\"Base.Report\"}}]}");
        File.WriteAllText(Path.Combine(root, "Informe", "Base.Report", "definition.pbir"), "{}");
        File.WriteAllText(Path.Combine(root, "Informe", "Base.SemanticModel", "definition", "model.tmdl"), "model Model");
        var excel = Path.Combine(root, "Ventas.xlsx"); ExcelImportTests.CreateWorkbook(excel);
        var client = new Client(Guid.NewGuid(), "Prueba", pbip);
        return (client, new(client.Id, excel, "", "Ventas", SafeFiles.Hash(excel), "aprobado", "FilesReady"), new Settings(), root);
    }
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        await test("Carga: archivos creados y Ready anterior no equivalen a datos verificados", () =>
        {
            var f = Fixture(); assert(ExcelReportState.FilesBuilt(f.Job)); assert(!ExcelReportState.DataReady(f.Job));
            assert(!ExcelReportState.DataReady(f.Job with { Status = "Ready" })); return Task.CompletedTask;
        });
        await test("Carga: NoData → actualizar → verificar → guardar caché, con backup y Excel intacto", async () =>
        {
            var f = Fixture(); var gateway = new FakeGateway(f.Client) { Loaded = false };
            var result = await Prepare(f, gateway);
            assert(gateway.RefreshCount == 1 && gateway.SaveCount == 1); assert(result.Tables.Single().Rows == 420);
            assert(result.IsCurrent(f.Client, f.Job)); assert(Directory.EnumerateDirectories(Path.Combine(f.Root, "Backups")).Any());
            assert(SafeFiles.Hash(f.Job.ImportedFilePath) == f.Job.SourceSha256);
        });
        await test("Carga: datos ya cargados se guardan sin refrescar ni regenerar el informe", async () =>
        {
            var f = Fixture(); var gateway = new FakeGateway(f.Client);
            var result = await Prepare(f, gateway); assert(gateway.RefreshCount == 0 && gateway.SaveCount == 1);
            assert(ExcelReportState.DataReady(f.Job with { Status = "Ready", DataVerification = result }));
            File.AppendAllText(result.Caches[0].Path, "caché cambiado"); assert(!result.IsCurrent(f.Client, f.Job));
        });
        await test("Carga: primera apertura permite estado interno pendiente y guarda después de actualizar", async () =>
        {
            var f = Fixture(); var gateway = new FakeGateway(f.Client) { Closed = true, Unsaved = true, Loaded = false };
            var result = await Prepare(f, gateway);
            assert(gateway.OpenCount == 1 && gateway.ShowCount == 1 && gateway.Visible && gateway.RefreshCount == 1 && gateway.SaveCount == 1 && result.IsCurrent(f.Client, f.Job));
        });
        await test("Carga: Abrir informe fuerza actualización aunque ya tuviera datos", async () =>
        {
            var f = Fixture(); var gateway = new FakeGateway(f.Client);
            var result = await new ReportDataPreparationService(gateway).PrepareAsync(f.Client, f.Settings, f.Job,
                Path.Combine(f.Root, "Backups"), Progress, CancellationToken.None, refreshOnOpen: true);
            assert(gateway.RefreshCount == 1 && result.IsCurrent(f.Client, f.Job));
        });
        await test("Carga: Power BI ocupado se espera sin confundirlo con otra ventana", async () =>
        {
            var f = Fixture(); var gateway = new FakeGateway(f.Client) { BusyReads = 1 };
            var result = await Prepare(f, gateway); assert(result.Tables.Single().Rows == 420 && gateway.SaveCount == 1);
        });
        await test("Carga: cambiar Excel o modelo invalida la verificación guardada", async () =>
        {
            var f = Fixture(); var result = await Prepare(f, new FakeGateway(f.Client));
            File.AppendAllText(Path.Combine(f.Client.Folder, "Base.SemanticModel", "definition", "model.tmdl"), "\nchanged");
            assert(!result.IsCurrent(f.Client, f.Job));
            File.AppendAllText(f.Job.ImportedFilePath, "changed"); assert(!result.IsCurrent(f.Client, f.Job));
        });
        await Reject("ventana equivocada", f => new FakeGateway(f.Client) { WrongReport = true }, assert);
        await Reject("cambios sin guardar en una ventana existente", f => new FakeGateway(f.Client) { Unsaved = true }, assert);
        await Reject("fuente distinta", f => new FakeGateway(f.Client) { SourcesMatch = false }, assert);
        await Reject("filas cero aunque el motor diga Ready", f => new FakeGateway(f.Client) { Rows = 0 }, assert, TimeSpan.FromMilliseconds(200));
        await Reject("error de permisos al actualizar", f => new FakeGateway(f.Client) { Loaded = false, RefreshError = true }, assert);
        await Reject("no termina la carga", f => new FakeGateway(f.Client) { Loaded = false, NeverLoads = true }, assert, TimeSpan.FromMilliseconds(200));
        await Reject("carga anterior no prueba que terminó la actualización", f => new FakeGateway(f.Client) { Loaded = false, OldRefresh = true }, assert, TimeSpan.FromMilliseconds(200));
        await Reject("el guardado no conserva caché", f => new FakeGateway(f.Client) { WriteCache = false }, assert, TimeSpan.FromMilliseconds(200));
        await test("Carga: cancelación no guarda ni declara listo", async () =>
        {
            var f = Fixture(); var gateway = new FakeGateway(f.Client); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
            try { await Prepare(f, gateway, ct: cancellation.Token); throw new Exception("Faltó cancelar"); }
            catch (OperationCanceledException) { assert(gateway.SaveCount == 0); }
        });
        await test("Carga: Excel modificado durante el refresco bloquea el guardado", async () =>
        {
            var f = Fixture(); var gateway = new FakeGateway(f.Client) { Loaded = false, OnRefresh = () => File.AppendAllText(f.Job.ImportedFilePath, "changed") };
            try { await Prepare(f, gateway); throw new Exception("Se aceptó un Excel cambiado"); }
            catch (IOException) { assert(gateway.SaveCount == 0); }
        });

        async Task Reject(string name, Func<(Client Client, ExcelReportJob Job, Settings Settings, string Root), FakeGateway> create, Action<bool> check, TimeSpan? timeout = null)
        {
            await test("Carga: bloquea " + name, async () =>
            {
                var f = Fixture(); var gateway = create(f);
                try { await Prepare(f, gateway, timeout); throw new Exception("Se aceptó una carga no comprobada"); }
                catch (IOException) { check(!ExcelReportState.DataReady(f.Job)); if (gateway.Unsaved || gateway.WrongReport || !gateway.SourcesMatch) check(gateway.SaveCount == 0 && gateway.RefreshCount == 0); }
            });
        }
    }
    private static Task<ReportDataVerification> Prepare((Client Client, ExcelReportJob Job, Settings Settings, string Root) f, FakeGateway gateway, TimeSpan? timeout = null, CancellationToken ct = default) =>
        new ReportDataPreparationService(gateway, timeout).PrepareAsync(f.Client, f.Settings, f.Job, Path.Combine(f.Root, "Backups"), Progress, ct);

    private sealed class FakeGateway(Client client) : IDesktopDataGateway
    {
        public bool Loaded = true, SourcesMatch = true, Unsaved, WrongReport, RefreshError, NeverLoads, OldRefresh, WriteCache = true;
        public long Rows = 420;
        public int RefreshCount, SaveCount, OpenCount, ShowCount;
        public bool Closed, Visible;
        public int BusyReads;
        public Action? OnRefresh;
        public Task<DesktopSession?> FindAsync(Client value, CancellationToken ct)
        { ct.ThrowIfCancellationRequested(); if (BusyReads-- > 0) throw new DesktopBusyException(); return Task.FromResult<DesktopSession?>(Closed ? null : new(987654, WrongReport ? client.ProjectPath + ".otro" : client.ProjectPath, "localhost:12345", "fixture", Unsaved)); }
        public void Open(Client value, Settings settings) => throw new Exception("La preparación debe usar su apertura controlada.");
        public void OpenForPreparation(Client value, Settings settings) { if (!Closed) throw new Exception("No se debe abrir un informe existente en esta prueba."); Closed = false; OpenCount++; }
        public Task ShowPreparationAsync(DesktopSession session, CancellationToken ct) { ct.ThrowIfCancellationRequested(); Visible = true; ShowCount++; return Task.CompletedTask; }
        public Task<DesktopDataCheck> InspectAsync(DesktopSession session, string source, CancellationToken ct) =>
            Task.FromResult(new DesktopDataCheck(Loaded, SourcesMatch, [new("Ventas", Loaded ? Rows : 0)], 8, OldRefresh ? DateTimeOffset.UtcNow.AddDays(-1) : DateTimeOffset.UtcNow));
        public Task RefreshAsync(DesktopSession session, CancellationToken ct)
        { if (!Visible) throw new Exception("Power BI debe estar visible antes de actualizar."); RefreshCount++; if (RefreshError) throw new IOException("Faltan permisos"); Loaded = !NeverLoads; OnRefresh?.Invoke(); return Task.CompletedTask; }
        public Task SaveAsync(DesktopSession session, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); SaveCount++; Unsaved = false;
            if (WriteCache) foreach (var path in ReportDataVerification.CachePaths(client)) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, "datos procesados"); }
            return Task.CompletedTask;
        }
        public Task RefreshViewAsync(DesktopSession session, CancellationToken ct)
        { if (SaveCount == 0) throw new Exception("No se recarga una vista sin guardar primero."); return Task.CompletedTask; }
    }
}
