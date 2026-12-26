using PowerBI.IA.UI;

internal static class ExcelPlanDialogTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        await test("Propuesta UI: Crear informe habilitado se puede pulsar cuando el plan está listo", () => CheckDialog("Propuesta de ventas por mes.\nRESULTADO_PLAN: LISTO", true, DialogResult.OK, assert));
        await test("Propuesta UI: bloqueo explica el motivo y Reintentar lectura funciona", () => CheckDialog("La lectura completa del libro es el impedimento pendiente.\nRESULTADO_PLAN: DATOS_INSUFICIENTES", false, DialogResult.Ignore, assert));
        await test("Propuesta UI: respuesta sin estado no permite construir ni inventa aprobación", () => CheckDialog("Falta una respuesta de estado verificable.", false, DialogResult.Ignore, assert));
    }

    private static async Task CheckDialog(string plan, bool expectedReady, DialogResult expectedResult, Action<bool> assert)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Application.EnableVisualStyles();
                using var owner = new Form { ShowInTaskbar = false, Width = 1, Height = 1 };
                using var timer = new System.Windows.Forms.Timer { Interval = 150 };
                var client = "Prueba de interfaz " + Guid.NewGuid().ToString("N");
                Exception? failure = null;
                IEnumerable<Control> Children(Control root) { foreach (Control child in root.Controls) { yield return child; foreach (var nested in Children(child)) yield return nested; } }
                timer.Tick += (_, _) =>
                {
                    var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "Tu informe · " + client);
                    if (dialog == null) return;
                    timer.Stop();
                    try
                    {
                        var controls = Children(dialog).ToArray();
                        var create = controls.OfType<Button>().Single(b => b.Text == "Crear informe"); assert(create.Enabled == expectedReady);
                        if (expectedReady) create.PerformClick();
                        else
                        {
                            assert(controls.OfType<Label>().Any(label => label.Text.Contains("Reintentá", StringComparison.OrdinalIgnoreCase)));
                            var retry = controls.OfType<Button>().Single(b => b.Text == "Reintentar lectura"); assert(retry.Enabled && retry.Visible); retry.PerformClick();
                        }
                    }
                    catch (Exception ex) { failure = ex; dialog.DialogResult = DialogResult.Cancel; }
                };
                owner.Show(); timer.Start(); var result = ExcelPlanDialog.Review(owner, client, plan);
                if (failure != null) throw failure;
                assert(result == expectedResult); done.TrySetResult();
            }
            catch (Exception ex) { done.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }
}
