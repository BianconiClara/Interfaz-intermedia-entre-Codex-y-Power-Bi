using System.Diagnostics;
using PowerBI.IA.Services;

internal static class ClientFilesTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        var root = Path.Combine(Path.GetTempPath(), "PowerBI_IA_file_tests_" + Guid.NewGuid().ToString("N"));
        var library = Path.Combine(root, "Archivos de clientes");
        var outside = Path.Combine(root, "Archivos originales"); Directory.CreateDirectory(outside);
        var service = new ClientFilesService(library);
        var source = Path.Combine(outside, "Ventas de enero.xlsx"); File.WriteAllText(source, "contenido original de prueba");
        async Task Reject(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex) when (ex is IOException or ArgumentException) { return; }
            throw new Exception("Expected rejection.");
        }
        Task Sync(Action action) { action(); return Task.CompletedTask; }

        await test("Archivos: crear cliente sin Power BI y volver a elegir carpeta existente", () => Sync(() =>
        {
            var client = service.CreateClient(" ACME SRL ");
            assert(client == Path.Combine(library, "ACME SRL")); assert(Directory.Exists(client));
            assert(service.CreateClient("ACME SRL") == client); assert(service.GetFolder("ACME SRL") == client);
            assert(service.ListClients().Single().Name == "ACME SRL");
            assert(!Directory.GetFiles(client, "*.pbip").Any());
        }));
        await test("Archivos: subir copia desde otra carpeta y conservar original", async () =>
        {
            var before = SafeFiles.Hash(source);
            var uploaded = await service.UploadAsync("ACME SRL", new[] { source });
            assert(uploaded.Count == 1); assert(uploaded[0] == Path.Combine(service.GetFolder("ACME SRL"), Path.GetFileName(source)));
            assert(File.Exists(source)); assert(SafeFiles.Hash(source) == before); assert(SafeFiles.Hash(uploaded[0]) == before);
            var entry = service.ListEntries("ACME SRL").Single();
            assert(entry.Name == Path.GetFileName(source)); assert(!entry.IsFolder); assert(entry.Size == new FileInfo(source).Length);
            assert(entry.RelativePath == Path.GetFileName(source)); assert(entry.Modified == File.GetLastWriteTime(entry.FullPath));
        });
        await test("Archivos: cambios hechos con Explorador aparecen al actualizar", () => Sync(() =>
        {
            var client = service.GetFolder("ACME SRL");
            var manual = Path.Combine(client, "Notas agregadas.txt"); File.WriteAllText(manual, "agregado directamente desde disco");
            assert(service.ListEntries("ACME SRL").Any(e => e.Name == Path.GetFileName(manual)));
            File.WriteAllText(manual, "nuevo tamaño"); assert(service.ListEntries("ACME SRL").Single(e => e.Name == Path.GetFileName(manual)).Size == new FileInfo(manual).Length);
            Directory.CreateDirectory(Path.Combine(library, "Cliente creado en Explorador"));
            assert(service.ListClients().Any(c => c.Name == "Cliente creado en Explorador"));
        }));
        await test("Archivos: subcarpetas y rutas relativas dentro del cliente", async () =>
        {
            var year = Path.Combine(service.GetFolder("ACME SRL"), "Año 2026"); Directory.CreateDirectory(year);
            var uploaded = await service.UploadAsync("ACME SRL", new[] { source }, "Año 2026");
            assert(uploaded.Single() == Path.Combine(year, Path.GetFileName(source)));
            var folder = service.ListEntries("ACME SRL").Single(e => e.IsFolder); assert(folder.Name == "Año 2026"); assert(folder.Size == 0);
            var entry = service.ListEntries("ACME SRL", "Año 2026").Single(); assert(entry.RelativePath == Path.Combine("Año 2026", Path.GetFileName(source)));
            assert(service.GetFolder("ACME SRL", ".") == service.GetFolder("ACME SRL"));
        });
        await test("Archivos: nombres repetidos se renombran sin sobreescribir archivos ni carpetas", async () =>
        {
            var client = service.CreateClient("Duplicados"); var name = Path.GetFileName(source);
            var existing = Path.Combine(client, name); File.WriteAllText(existing, "conservar este archivo");
            Directory.CreateDirectory(Path.Combine(client, "Ventas de enero (2).xlsx"));
            var first = await service.UploadAsync("Duplicados", new[] { source }); assert(Path.GetFileName(first.Single()) == "Ventas de enero (3).xlsx");
            var second = await service.UploadAsync("Duplicados", new[] { source }); assert(Path.GetFileName(second.Single()) == "Ventas de enero (4).xlsx");
            assert(File.ReadAllText(existing) == "conservar este archivo"); assert(Directory.Exists(Path.Combine(client, "Ventas de enero (2).xlsx")));
        });
        await test("Archivos: nombres de cliente inválidos y archivo que ocupa nombre de carpeta", async () =>
        {
            foreach (var name in new[] { "", "..", "../escape", "CON", "NUL.txt", "a/b" }) await Reject(() => Sync(() => service.CreateClient(name)));
            File.WriteAllText(Path.Combine(library, "No es carpeta"), "conservar");
            await Reject(() => Sync(() => service.CreateClient("No es carpeta")));
            assert(File.ReadAllText(Path.Combine(library, "No es carpeta")) == "conservar");
        });
        await test("Archivos: rutas fuera del cliente y clientes ausentes se rechazan", async () =>
        {
            foreach (var relative in new[] { "..", "../Duplicados", outside })
            {
                await Reject(() => Sync(() => service.GetFolder("ACME SRL", relative)));
                await Reject(async () => await service.UploadAsync("ACME SRL", new[] { source }, relative));
            }
            await Reject(() => Sync(() => service.GetFolder("Cliente inexistente")));
            await Reject(async () => await service.UploadAsync("ACME SRL", new[] { Path.Combine(outside, "No existe.xlsx") }));
            assert(!Directory.Exists(Path.Combine(root, "escape")));
        });
        await test("Archivos: el listado oculta solamente temporales de subida propios", () => Sync(() =>
        {
            var client = service.CreateClient("Temporales");
            File.WriteAllText(Path.Combine(client, ".powerbi-ia-upload-" + Guid.NewGuid().ToString("N") + ".parcial"), "temporal de prueba");
            File.WriteAllText(Path.Combine(client, "presupuesto.parcial"), "archivo del usuario");
            assert(service.ListEntries("Temporales").Select(e => e.Name).SequenceEqual(new[] { "presupuesto.parcial" }));
        }));
        await test("Archivos: junctions no se listan, no se navegan y no se usan como destino", async () =>
        {
            var client = service.CreateClient("Enlaces"); var link = Path.Combine(client, "Redirección"); CreateJunction(link, outside);
            assert(!service.ListEntries("Enlaces").Any(e => e.Name == "Redirección"));
            await Reject(() => Sync(() => service.GetFolder("Enlaces", "Redirección")));
            await Reject(async () => await service.UploadAsync("Enlaces", new[] { source }, "Redirección"));
            var rootLink = Path.Combine(library, "Cliente enlazado"); CreateJunction(rootLink, outside);
            assert(!service.ListClients().Any(c => c.Name == "Cliente enlazado"));
            await Reject(() => Sync(() => service.CreateClient("Cliente enlazado")));
        });
        await test("Archivos: junction colgante no permite crear una carpeta fuera de la raíz", async () =>
        {
            var target = Path.Combine(root, "Destino de enlace vacío"); Directory.CreateDirectory(target);
            var link = Path.Combine(library, "Enlace colgante"); CreateJunction(link, target);
            Directory.Delete(target, false); // Only the empty directory created by this fixture.
            await Reject(() => Sync(() => service.CreateClient("Enlace colgante")));
            assert(!Directory.Exists(target)); assert(!service.ListClients().Any(c => c.Name == "Enlace colgante"));
        });
        await test("Archivos: cancelación previa no agrega archivos", async () =>
        {
            service.CreateClient("Cancelar antes"); using var cts = new CancellationTokenSource(); cts.Cancel();
            try { await service.UploadAsync("Cancelar antes", new[] { source }, ct: cts.Token); throw new Exception("No cancellation"); }
            catch (OperationCanceledException) { assert(service.ListEntries("Cancelar antes").Count == 0); assert(File.Exists(source)); }
        });
        await test("Archivos: cancelar copia en curso elimina solo el temporal y conserva original", async () =>
        {
            var bigSource = Path.Combine(outside, "Archivo grande.bin"); const long length = 128 * 1024 * 1024;
            using (var file = new FileStream(bigSource, FileMode.CreateNew, FileAccess.Write)) file.SetLength(length);
            var client = service.CreateClient("Cancelar copia"); using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var watcher = new FileSystemWatcher(client) { NotifyFilter = NotifyFilters.FileName, EnableRaisingEvents = true };
            watcher.Created += (_, e) => { if (e.Name?.EndsWith(".parcial", StringComparison.Ordinal) == true) cts.Cancel(); };
            try { await service.UploadAsync("Cancelar copia", new[] { bigSource }, ct: cts.Token); throw new Exception("No cancellation"); }
            catch (OperationCanceledException)
            {
                assert(new FileInfo(bigSource).Length == length); assert(!Directory.GetFiles(client).Any()); assert(service.ListEntries("Cancelar copia").Count == 0);
            }
        });
    }

    private static void CreateJunction(string path, string target)
    {
        var info = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "/d", "/c", "mklink", "/J", path, target }) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!; process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException("No se pudo crear la junction de prueba: " + process.StandardError.ReadToEnd());
    }
}
