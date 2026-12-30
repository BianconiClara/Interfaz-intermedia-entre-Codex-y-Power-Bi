using System.Diagnostics;
using PowerBI.IA.Models;
using PowerBI.IA.Persistence;
using PowerBI.IA.Services;
using PowerBI.IA.UI;

internal static class FirstRunSetupTests
{
    public static int Run()
    {
        int passed = 0, failed = 0;
        var thread = new Thread(() =>
        {
            WindowsFormsSynchronizationContext.AutoInstall = false;
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            Control.CheckForIllegalCrossThreadCalls = true;
            void Test(string name, Action action)
            {
                try { action(); passed++; Console.WriteLine("PASS " + name); }
                catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex); }
            }
            static void Check(bool value, string message) { if (!value) throw new Exception(message); }
            static void Pump(Func<bool> until)
            {
                var watch = Stopwatch.StartNew();
                while (!until()) { Application.DoEvents(); Thread.Sleep(10); if (watch.Elapsed > TimeSpan.FromSeconds(10)) throw new Exception("UI timeout"); }
                Application.DoEvents();
            }
            static T Find<T>(Control root, string name) where T : Control => root.Controls.Find(name, true).OfType<T>().Single();
            static (Settings Settings, FakeSetup Backend, SetupWizardForm Form) Wizard()
            {
                var root = Path.Combine(Path.GetTempPath(), "PowerBI_setup_UI_" + Guid.NewGuid().ToString("N"));
                var settings = new Settings { ClientsFolder = Path.Combine(root, "Clientes"), FilesFolder = Path.Combine(root, "Archivos") };
                var backend = new FakeSetup(); var form = new SetupWizardForm(settings, backend); form.Show(); Application.DoEvents();
                return (settings, backend, form);
            }
            static void Prepare(SetupWizardForm form)
            {
                Find<Button>(form, "PrepareComputer").PerformClick();
                Pump(() => Find<Button>(form, "PrepareComputer").Enabled);
            }
            Test("Setup: starts with no executable pickers and blocks login until preparation", () =>
            {
                var f = Wizard(); using var form = f.Form;
                Check(!Find<Button>(form, "SignInChatGPT").Enabled && !Find<Button>(form, "FinishSetup").Enabled, "Premature action enabled");
                Check(Find<TextBox>(form, "ReportsFolder").ReadOnly && !f.Settings.SetupComplete, "Setup completed without checks");
            });
            Test("Setup: preparation enables browser login; verified account enables completion", () =>
            {
                var f = Wizard(); using var form = f.Form; Prepare(form);
                Check(f.Backend.Prepared && Find<Button>(form, "SignInChatGPT").Enabled, "Preparation did not enable login");
                Check(!Find<Button>(form, "FinishSetup").Enabled, "Unverified account accepted");
                Find<Button>(form, "SignInChatGPT").PerformClick();
                Pump(() => Find<Button>(form, "FinishSetup").Enabled);
                Find<Button>(form, "FinishSetup").PerformClick();
                Pump(() => form.Completed);
                Check(f.Settings.SetupComplete && f.Backend.LastFolder != null, "Completion did not configure default folders");
                Check(form.Visible, "Ready screen was skipped");
                Find<Button>(form, "FinishSetup").PerformClick();
                Check(!form.Visible && form.DialogResult == DialogResult.OK, "Create first report did not leave wizard");
            });
            Test("Setup: installation failure allows retry and never marks ready", () =>
            {
                var f = Wizard(); using var form = f.Form; f.Backend.FailPrepare = true; Prepare(form);
                Check(!form.Completed && !f.Settings.SetupComplete && !Find<Button>(form, "SignInChatGPT").Enabled, "Failed installation accepted");
                f.Backend.FailPrepare = false; Prepare(form);
                Check(Find<Button>(form, "SignInChatGPT").Enabled, "Retry did not recover");
            });
            Test("Setup: cancelled browser login keeps completion disabled", () =>
            {
                var f = Wizard(); using var form = f.Form; Prepare(form); f.Backend.WaitForCancellation = true;
                Find<Button>(form, "SignInChatGPT").PerformClick();
                Find<Button>(form, "SetupLater").PerformClick();
                Pump(() => Find<Button>(form, "PrepareComputer").Enabled);
                Check(!form.Completed && !f.Settings.SetupComplete && !Find<Button>(form, "FinishSetup").Enabled, "Cancelled login marked ready");
            });
            Test("Setup: failed final checks preserve pending state and support retry", () =>
            {
                var f = Wizard(); using var form = f.Form; f.Backend.LoggedIn = true; Prepare(form);
                f.Backend.FailComplete = true; Find<Button>(form, "FinishSetup").PerformClick();
                Pump(() => Find<Button>(form, "FinishSetup").Enabled);
                Check(!f.Settings.SetupComplete && !form.Completed, "Failed final check accepted");
                f.Backend.FailComplete = false; Find<Button>(form, "FinishSetup").PerformClick(); Pump(() => form.Completed);
            });
            Test("Setup: reviewing an existing installation preserves custom storage", () =>
            {
                var settings = new Settings { SetupComplete = true, ClientsFolder = @"C:\Custom clients", FilesFolder = @"C:\Other files" };
                var backend = new FakeSetup { LoggedIn = true };
                using var form = new SetupWizardForm(settings, backend); form.Show(); Application.DoEvents(); Prepare(form);
                Find<Button>(form, "FinishSetup").PerformClick(); Pump(() => form.Completed);
                Check(backend.LastFolder == null && settings.ClientsFolder == @"C:\Custom clients" && settings.FilesFolder == @"C:\Other files", "Custom folders replaced");
            });
            Test("Setup: configure later leaves first-run state pending", () =>
            {
                var f = Wizard(); using var form = f.Form; Find<Button>(form, "SetupLater").PerformClick();
                Check(!f.Settings.SetupComplete && !form.Completed && form.DialogResult == DialogResult.Cancel, "Skipping marked ready");
            });
            Test("Template: bundled clean project copies outside installation and is reusable", () =>
            {
                var root = Path.Combine(Path.GetTempPath(), "PowerBI_setup_template_" + Guid.NewGuid().ToString("N"));
                var store = new LocalStore(root); var service = new FirstRunSetupService(store); var settings = new Settings();
                var folder = service.EnsureTemplate(settings);
                Check(folder.StartsWith(root) && folder == settings.TemplateFolder, "Template was not configured in user storage");
                FirstRunSetupService.ValidateTemplate(folder);
                var model = string.Join("\n", Directory.EnumerateFiles(folder, "*.tmdl", SearchOption.AllDirectories).Select(File.ReadAllText));
                Check(!model.Contains("partition ") && !model.Contains("table ") && !model.Contains("measure "), "Private or example data shipped");
                var snapshot = SafeFiles.Snapshot(folder);
                Check(service.EnsureTemplate(settings) == folder && snapshot.All(p => SafeFiles.Hash(Path.Combine(folder, p.Key)) == p.Value), "Second setup overwrote template");
                var custom = Path.Combine(root, "Mi plantilla"); SafeFiles.Copy(folder, custom); settings.TemplateFolder = custom;
                Check(service.EnsureTemplate(settings) == custom, "Valid custom template replaced");
                settings.ClientsFolder = Path.Combine(root, "Clientes");
                var originalPlatform = File.ReadAllText(Path.Combine(custom, "Base.Report", ".platform"));
                var first = new ProjectService().FromTemplate("Uno", settings);
                var second = new ProjectService().FromTemplate("Dos", settings);
                var firstPlatform = File.ReadAllText(Path.Combine(first.Folder, "Base.Report", ".platform"));
                var secondPlatform = File.ReadAllText(Path.Combine(second.Folder, "Base.Report", ".platform"));
                Check(firstPlatform != originalPlatform && firstPlatform != secondPlatform
                    && File.ReadAllText(Path.Combine(custom, "Base.Report", ".platform")) == originalPlatform, "Copied reports share identity or modified the template");
                var info = service.PreparationStartInfo();
                Check(info.ArgumentList.Contains("-FromApp") && info.ArgumentList.Contains(store.Root) && !info.UseShellExecute && info.CreateNoWindow, "Unsafe or incomplete setup process arguments");
            });
            Test("Template: incomplete custom template fails without overwrite", () =>
            {
                var root = Path.Combine(Path.GetTempPath(), "PowerBI_setup_broken_" + Guid.NewGuid().ToString("N"));
                var store = new LocalStore(root); var folder = Path.Combine(root, "Custom"); Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "notes.txt"), "Keep");
                try { new FirstRunSetupService(store).EnsureTemplate(new Settings { TemplateFolder = folder }); throw new Exception("Invalid template accepted"); }
                catch (IOException) { Check(File.ReadAllText(Path.Combine(folder, "notes.txt")) == "Keep", "Custom data modified"); }
            });
            Test("Setup UI: minimum window remains scrollable", () =>
            {
                var f = Wizard(); using var form = f.Form; form.Size = form.MinimumSize; Application.DoEvents();
                var page = form.Controls.OfType<FlowLayoutPanel>().Single();
                Check(page.AutoScroll && page.VerticalScroll.Visible, "Small display cannot reach setup actions");
            });
            static void Await(Task task) { Pump(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
            static (LocalStore Store, Settings Settings, IsolatedSetup Service, string Script) ProcessFixture()
            {
                var root = Path.Combine(Path.GetTempPath(), "Power BI setup process " + Guid.NewGuid().ToString("N"));
                var app = Path.Combine(root, "App con espacios"); Directory.CreateDirectory(Path.Combine(app, "Setup"));
                SafeFiles.Copy(Path.Combine(AppContext.BaseDirectory, "Templates"), Path.Combine(app, "Templates"));
                var store = new LocalStore(Path.Combine(root, "Estado de prueba"));
                var marker = Path.Combine(store.Root, "prepared.txt");
                var service = new IsolatedSetup(store, app, marker);
                return (store, new Settings(), service, Path.Combine(app, "Setup", "Instalar-requisitos.ps1"));
            }
            Test("Setup process: embedded preparation handles spaces, preserves settings, configures base and verifies final state", () =>
            {
                var f = ProcessFixture();
                File.WriteAllText(f.Script, "param([switch]$FromApp,[string]$AppFolder,[string]$StateFolder)\nif (!$FromApp) { exit 9 }\nSet-Content -LiteralPath (Join-Path $StateFolder 'prepared.txt') -Value 'OK'\nWrite-Output 'Fixture prepared'\nexit 0\n");
                f.Settings.VsCodePath = "Preservar";
                Await(f.Service.PrepareAsync(f.Settings, new Progress<string>(), CancellationToken.None));
                Check(File.Exists(Path.Combine(f.Store.Root, "prepared.txt")) && !f.Settings.SetupComplete && f.Settings.VsCodePath == "Preservar", "Preparation changed unrelated settings or marked ready");
                try { Await(f.Service.CompleteAsync(f.Settings, Path.Combine(f.Store.Root, "Mis informes"), CancellationToken.None)); throw new Exception("Unverified account accepted"); }
                catch (IOException) { Check(!f.Store.Read("settings", () => new Settings()).SetupComplete, "Failed verification persisted ready"); }
                f.Service.LoggedIn = true;
                Await(f.Service.CompleteAsync(f.Settings, Path.Combine(f.Store.Root, "Mis informes"), CancellationToken.None));
                var saved = f.Store.Read("settings", () => new Settings());
                Check(saved.SetupComplete && Directory.Exists(saved.ClientsFolder) && Directory.Exists(saved.FilesFolder) && Directory.Exists(saved.TemplateFolder), "Ready state is missing required folders");
                Check(saved.VsCodePath == "Preservar", "Unrelated preferences replaced");
            });
            Test("Setup process: failed preparation never advances", () =>
            {
                var f = ProcessFixture(); File.WriteAllText(f.Script, "exit 7\n");
                try { Await(f.Service.PrepareAsync(f.Settings, new Progress<string>(), CancellationToken.None)); throw new Exception("Failed process accepted"); }
                catch (IOException) { Check(!f.Settings.SetupComplete && !f.Store.Read("settings", () => new Settings()).SetupComplete, "Failed process marked ready"); }
            });
            Test("Setup process: cancellation stops preparation and preserves pending state", () =>
            {
                var f = ProcessFixture(); File.WriteAllText(f.Script, "Start-Sleep -Seconds 30\n");
                using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                try { Await(f.Service.PrepareAsync(f.Settings, new Progress<string>(), cancel.Token)); throw new Exception("Cancelled process accepted"); }
                catch (OperationCanceledException) { Check(!f.Settings.SetupComplete && !File.Exists(Path.Combine(f.Store.Root, "prepared.txt")), "Cancelled process advanced"); }
            });
            // A screenshot of the actual WinForms onboarding, with simulated missing tools.
            var screenshotFixture = Wizard(); using var screenshotForm = screenshotFixture.Form;
            var output = Path.Combine(AppContext.BaseDirectory, "setup-preview.png");
            using var bitmap = new Bitmap(screenshotForm.Width, screenshotForm.Height);
            screenshotForm.DrawToBitmap(bitmap, new Rectangle(Point.Empty, screenshotForm.Size)); bitmap.Save(output);
            Console.WriteLine("UI preview: " + output);
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(90))) { Console.Error.WriteLine("FAIL Setup tests timed out"); return 1; }
        Console.WriteLine($"RESULT: {passed} passed, {failed} failed."); return failed == 0 ? 0 : 1;
    }

    private sealed class FakeSetup : IFirstRunSetupService
    {
        public bool Prepared, LoggedIn, FailPrepare, FailComplete, WaitForCancellation;
        public string? LastFolder;
        public Task<IReadOnlyList<CheckResult>> InspectAsync(Settings settings, CancellationToken ct) => Task.FromResult<IReadOnlyList<CheckResult>>([new("Codex", Prepared, "")]);
        public Task PrepareAsync(Settings settings, IProgress<string> progress, CancellationToken ct)
        {
            settings.SetupComplete = false;
            if (FailPrepare) throw new IOException("Prueba: falta conexión a Internet. Reintentá.");
            Prepared = true; return Task.CompletedTask;
        }
        public async Task SignInAsync(Settings settings, CancellationToken ct)
        {
            if (WaitForCancellation) await Task.Delay(Timeout.Infinite, ct);
            LoggedIn = true;
        }
        public Task VerifyAccountAsync(Settings settings, CancellationToken ct) => LoggedIn ? Task.CompletedTask : Task.FromException(new IOException("Falta iniciar sesión"));
        public Task CompleteAsync(Settings settings, string? reportsFolder, CancellationToken ct)
        {
            if (FailComplete || !Prepared || !LoggedIn) throw new IOException("Prueba: no se completó la verificación final");
            LastFolder = reportsFolder; settings.SetupComplete = true; return Task.CompletedTask;
        }
    }

    private sealed class IsolatedSetup(LocalStore store, string app, string marker) : FirstRunSetupService(store, app)
    {
        public bool LoggedIn;
        public override Task<IReadOnlyList<CheckResult>> InspectAsync(Settings settings, CancellationToken ct) => Task.FromResult<IReadOnlyList<CheckResult>>([new("Fixture", File.Exists(marker), "")]);
        public override Task VerifyAccountAsync(Settings settings, CancellationToken ct) => LoggedIn ? Task.CompletedTask : Task.FromException(new IOException("Fixture requires login"));
    }
}
