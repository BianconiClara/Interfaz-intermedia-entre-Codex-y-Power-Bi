using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using PowerBI.IA.Models;
using PowerBI.IA.Persistence;
using PowerBI.IA.Services;
using PowerBI.IA.UI;

internal static class ReportWizardTests
{
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        var root = Path.Combine(Path.GetTempPath(), "PowerBI_wizard_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        var valid = Path.Combine(root, "Ventas.xlsx"); ExcelImportTests.CreateWorkbook(valid);
        var service = new ExcelImportService();
        async Task Reject(string name, string[] paths, string expected)
        {
            await test("Asistente archivo: " + name, async () =>
            {
                try { await service.InspectSelectionAsync(paths); throw new Exception("Se aceptó un archivo inválido"); }
                catch (ArchivoInvalidoException ex) { assert(ex.Message.Contains(expected, StringComparison.OrdinalIgnoreCase)); }
            });
        }
        var pdf = Path.Combine(root, "factura.pdf"); File.WriteAllText(pdf, "%PDF-1.7 factura");
        var renamed = Path.Combine(root, "Falso.xlsx"); File.Copy(pdf, renamed);
        var broken = Path.Combine(root, "Dañado.xlsx"); File.WriteAllBytes(broken, [0x50, 0x4b, 0x03, 0x04, 1, 2, 3]);
        var zero = Path.Combine(root, "Cero.xlsx"); File.WriteAllBytes(zero, []);
        var empty = Path.Combine(root, "Vacío.xlsx"); ExcelImportTests.CreateWorkbook(empty, firstSheetXml: "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData/></worksheet>");
        var encrypted = Path.Combine(root, "Contraseña.xlsx"); File.WriteAllBytes(encrypted, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0]);
        await Reject("PDF", [pdf], ".xlsx");
        await Reject("PDF renombrado", [renamed], "No pudimos leer");
        await Reject("ZIP truncado", [broken], "dañado");
        var badTail = Path.Combine(root, "XmlTruncado.xlsx");
        var rows = string.Concat(Enumerable.Range(1, 110).Select(i => $"<row r='{i}'><c r='A{i}'><v>{i}</v></c></row>"));
        ExcelImportTests.CreateWorkbook(badTail, firstSheetXml: "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData>" + rows + "<row><c>");
        await Reject("XML dañado después de las primeras cien filas", [badTail], "dañado");
        await Reject("cero bytes", [zero], "vacío");
        await Reject("libro sin celdas", [empty], "no contiene datos");
        await Reject("contenedor cifrado", [encrypted], "contraseña");
        await Reject("varios archivos", [valid, valid], "un solo Excel");
        await Reject("selección vacía", [], "un solo Excel");
        await Reject("archivo desaparecido", [Path.Combine(root, "Ausente.xlsx")], "No se encontró");
        await test("Asistente archivo: bloqueo exclusivo y recuperación", async () =>
        {
            using (var locked = new FileStream(valid, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try { await service.InspectAsync(valid); throw new Exception("No se rechazó el bloqueo"); }
                catch (ArchivoInvalidoException ex) { assert(ex.Message.Contains("bloqueado")); }
            }
            assert((await service.InspectAsync(valid)).Sheets.Count == 2);
        });
        await test("Clientes: normalización y sugerencias no cambian el nombre guardado", () =>
        {
            assert(ClientNames.Normalize("  JOSÉ   Pérez ") == ClientNames.Normalize("jose perez"));
            assert(ClientNames.Match("jose perez", ["José Pérez"]) == "José Pérez");
            assert(ClientNames.Suggestions("Jose Peres", ["José Pérez"]).Single() == "José Pérez");
            assert(ClientNames.Match("Otro", ["José Pérez"]) == null); return Task.CompletedTask;
        });
        await test("Clientes: nuevo y existente conservan informes, Excel, plantilla y registros", async () =>
        {
            var template = Path.Combine(root, "Template"); Directory.CreateDirectory(template);
            Directory.CreateDirectory(Path.Combine(template, "Base.Report")); Directory.CreateDirectory(Path.Combine(template, "Base.SemanticModel"));
            File.WriteAllText(Path.Combine(template, "Base.pbip"), "{\"artifacts\":[{\"report\":{\"path\":\"Base.Report\"}}]}");
            File.WriteAllText(Path.Combine(template, "Base.Report", "definition.pbir"), "{}");
            File.WriteAllText(Path.Combine(template, "Base.SemanticModel", "model.tmdl"), "model Model");
            var settings = new Settings { TemplateFolder = template, ClientsFolder = Path.Combine(root, "Clientes"), FilesFolder = Path.Combine(root, "Biblioteca") };
            var sourceHash = SafeFiles.Hash(valid); var templateBefore = SafeFiles.Snapshot(template);
            var first = await service.CreateReportAsync("José Pérez", valid, settings, [], "Ventas · Sobrio");
            var firstBefore = SafeFiles.Snapshot(first.Client.Folder);
            var second = await service.CreateReportAsync("  JOSE   PEREZ ", valid, settings, [first.Client], "Gastos · Moderno");
            assert(second.Client.Name == first.Client.Name); assert(second.Client.HomeFolder == first.Client.HomeFolder);
            assert(second.Client.Id != first.Client.Id && second.Client.Folder != first.Client.Folder);
            assert(Directory.EnumerateDirectories(settings.ClientsFolder).Count() == 1);
            assert(firstBefore.OrderBy(x => x.Key).SequenceEqual(SafeFiles.Snapshot(first.Client.Folder).OrderBy(x => x.Key)));
            assert(templateBefore.OrderBy(x => x.Key).SequenceEqual(SafeFiles.Snapshot(template).OrderBy(x => x.Key)));
            assert(sourceHash == SafeFiles.Hash(valid) && sourceHash == SafeFiles.Hash(second.ImportedFilePath));
            var third = await service.CreateReportAsync("jose perez", valid, settings, [], "Cobros · Colorido");
            assert(third.Client.HomeFolder == first.Client.HomeFolder);
            Directory.CreateDirectory(Path.Combine(settings.FilesFolder, "María López"));
            var libraryReport = await service.CreateReportAsync("maria lopez", valid, settings, [], "Ventas");
            assert(libraryReport.Client.Name == "María López");
            assert(libraryReport.Client.HomeFolder == Path.Combine(settings.FilesFolder, "María López"));
            assert(!Directory.Exists(Path.Combine(settings.ClientsFolder, "maria lopez")));
            var legacyRoot = Path.Combine(root, "Legacy"); Directory.CreateDirectory(legacyRoot);
            var legacy = new Client(Guid.NewGuid(), "Anterior", Path.Combine(legacyRoot, "Viejo.pbip")); File.WriteAllText(legacy.ProjectPath, "{}");
            var legacyBefore = SafeFiles.Snapshot(legacyRoot);
            var next = await service.CreateReportAsync("anterior", valid, settings, [legacy], "Ventas");
            assert(next.Client.HomeFolder == legacyRoot);
            assert(legacyBefore.OrderBy(x => x.Key).SequenceEqual(SafeFiles.Snapshot(legacyRoot).OrderBy(x => x.Key)));
            var store = new LocalStore(Path.Combine(root, "state")); store.Save("clients", new[] { first.Client, second.Client, legacy });
            assert(store.Read("clients", () => Array.Empty<Client>()).Length == 3);
        });
        await test("Clientes: una entrada inválida no crea carpetas del cliente", async () =>
        {
            var noCreate = Path.Combine(root, "NoCrearCliente");
            try { await service.CreateReportAsync("No crear", renamed, new Settings { ClientsFolder = noCreate }, [], "Ventas"); throw new Exception("Se aceptó Excel inválido"); }
            catch (ArchivoInvalidoException) { assert(!Directory.Exists(noCreate)); }
        });
        foreach (float scale in new[] { 1f, 1.25f, 1.5f })
            await test("Asistente UI: pasos, archivo, consentimiento y navegación (" + (scale == 1 ? "DPI nativo y clics de mouse" : $"escala simulada {scale:P0}") + ")", () => CheckUi(root, valid, pdf, scale, assert));
    }

    private static async Task CheckUi(string root, string valid, string pdf, float scale, Action<bool> assert)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();
                var store = new LocalStore(Path.Combine(root, "ui-" + scale));
                var clientFolder = Path.Combine(root, "UiClients-" + scale);
                var fileFolder = Path.Combine(root, "UiFiles-" + scale); Directory.CreateDirectory(Path.Combine(fileFolder, "José Pérez"));
                store.Save("settings", new Settings { SetupComplete = true, ClientsFolder = clientFolder, FilesFolder = fileFolder });
                using var form = new MainForm(store);
                IEnumerable<Control> Children(Control control) { foreach (Control child in control.Controls) { yield return child; foreach (var nested in Children(child)) yield return nested; } }
                T Get<T>(string name) where T : Control => Children(form).OfType<T>().Single(c => c.Name == name);
                Button Next() => Get<Button>("WizardNext");
                async Task ClickMouse(Button button)
                {
                    assert(button.Enabled && button.Visible);
                    // Synthetic resizing does not change Windows' native mouse hit-test metrics.
                    if (scale != 1) { button.PerformClick(); await Task.Delay(25); return; }
                    var previousCursor = Cursor.Position;
                    var screenPoint = button.PointToScreen(new Point(button.ClientSize.Width / 2, button.ClientSize.Height / 2));
                    SetCursorPos(screenPoint.X, screenPoint.Y);
                    var point = new IntPtr((button.ClientSize.Height / 2 << 16) | button.ClientSize.Width / 2);
                    SendMessage(button.Handle, 0x0200, IntPtr.Zero, point);
                    await Task.Delay(75);
                    SendMessage(button.Handle, 0x0201, new IntPtr(1), point);
                    SendMessage(button.Handle, 0x0202, IntPtr.Zero, point);
                    SetCursorPos(previousCursor.X, previousCursor.Y);
                    await Task.Delay(75);
                }
                void Back() => Children(form).OfType<Button>().Single(b => b.Text == "← Atrás").PerformClick();
                void Capture(string step)
                {
                    form.PerformLayout();
                    var artifacts = Path.GetFullPath("artifacts/wizard-smoke"); Directory.CreateDirectory(artifacts);
                    using var image = new Bitmap(form.Width, form.Height); form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                    var prefix = scale == 1 ? $"native-dpi{form.DeviceDpi}" : $"simulated-{(int)(scale * 100)}";
                    image.Save(Path.Combine(artifacts, $"{prefix}-{step}.png"));
                    File.WriteAllLines(Path.Combine(artifacts, $"{prefix}-{step}-layout.txt"), Children(form).Select(c => $"{c.GetType().Name} {c.Name} {c.Text.Replace(Environment.NewLine, " ")} {c.Bounds} Visible={c.Visible}"));
                    var buttonBounds = form.RectangleToClient(Next().RectangleToScreen(Next().ClientRectangle));
                    assert(form.ClientRectangle.Contains(buttonBounds));
                    assert(Screen.FromControl(form).WorkingArea.Contains(Next().RectangleToScreen(Next().ClientRectangle)));
                }
                async Task Drop(params string[] files)
                {
                    var data = new DataObject(DataFormats.FileDrop, files);
                    typeof(Control).GetMethod("OnDragDrop", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Get<Control>("WizardDrop"), [new DragEventArgs(data, 0, 0, 0, DragDropEffects.Copy, DragDropEffects.Copy)]);
                    for (int i = 0; i < 200 && Get<Label>("WizardFileName").Text == "Revisando el archivo…"; i++) await Task.Delay(25);
                    assert(Get<Label>("WizardFileName").Text != "Revisando el archivo…");
                }
                form.Shown += async (_, _) =>
                {
                    try
                    {
                        if (scale != 1) { var relative = scale * 96 / form.DeviceDpi; form.Scale(new SizeF(relative, relative)); }
                        typeof(MainForm).GetMethod("FitWindowToScreen", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
                        Children(form).OfType<Button>().Single(b => b.Text == "+ Crear informe nuevo").PerformClick();
                        assert(!Next().Enabled);
                        Get<TextBox>("WizardClientName").Text = "Cliente nuevo";
                        assert(Get<Label>("WizardClientStatus").Text.StartsWith("Cliente nuevo"));
                        assert(!Directory.Exists(clientFolder));
                        Get<TextBox>("WizardClientName").Text = "  JOSE  PEREZ ";
                        assert(Get<Label>("WizardClientStatus").Text.Contains("Cliente existente"));
                        await Drop(pdf); assert(Get<Label>("WizardFileError").Visible && !Next().Enabled);
                        await Drop(valid, valid); assert(Get<Label>("WizardFileError").Text.Contains("un solo Excel"));
                        await Drop(valid); assert(!Get<Label>("WizardFileError").Visible && Next().Enabled); Capture("datos");
                        assert(Get<Control>("WizardDrop").Height >= 150);
                        await ClickMouse(Next());
                        var extra = Get<TextBox>("WizardExtra"); extra.Text = "Comparar meses";
                        await ClickMouse(Children(form).OfType<Button>().Single(b => b.Text == "Moderno")); Capture("estilo");
                        assert(Children(form).OfType<Button>().Where(b => b.Text is "Moderno" or "Ventas").All(b => b.Height >= 80));
                        await ClickMouse(Next()); assert(Get<CheckBox>("WizardConsent").Visible && !Next().Enabled); Capture("crear");
                        Get<CheckBox>("WizardConsent").Checked = true; assert(Next().Enabled);
                        Back(); assert(Get<TextBox>("WizardExtra").Text == "Comparar meses");
                        foreach (var kind in new[] { "Ventas", "Gastos y resultados", "Cobros pendientes" })
                        foreach (var design in new[] { "Sobrio", "Moderno", "Colorido" })
                        {
                            await ClickMouse(Children(form).OfType<Button>().Single(b => b.Text == kind));
                            await ClickMouse(Children(form).OfType<Button>().Single(b => b.Text == design));
                            Get<TextBox>("WizardExtra").Focus();
                            await ClickMouse(Next());
                            assert(Get<CheckBox>("WizardConsent").Visible && !Next().Enabled);
                            assert(Children(form).OfType<Label>().Any(l => l.Text == kind + ", diseño " + design));
                            assert(Screen.FromControl(form).WorkingArea.Contains(Next().RectangleToScreen(Next().ClientRectangle)));
                            Back();
                        }
                        Back(); assert(Get<TextBox>("WizardClientName").Text == "  JOSE  PEREZ "); assert(Next().Enabled);
                        assert(!Directory.Exists(clientFolder)); assert(!File.Exists(Path.Combine(store.Root, "clients.json")));
                        done.TrySetResult();
                    }
                    catch (Exception ex) { done.TrySetException(ex); }
                    finally { form.Close(); }
                };
                Application.Run(form);
            }
            catch (Exception ex) { done.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
