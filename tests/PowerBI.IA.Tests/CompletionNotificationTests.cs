using System.ComponentModel;
using System.Reflection;
using PowerBI.IA.Persistence;
using PowerBI.IA.UI;

internal static class CompletionNotificationTests
{
    public static int Run()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var root = Path.Combine(Path.GetTempPath(), "PowerBI_notifications_" + Guid.NewGuid().ToString("N"));
                using var form = new MainForm(new LocalStore(root));
                // Isolate notification UI from startup checks and external tools.
                var events = (EventHandlerList)typeof(Component).GetProperty("Events", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                var shownKey = typeof(Form).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
                    .Single(field => field.Name.Contains("shown", StringComparison.OrdinalIgnoreCase)).GetValue(null)!;
                events.RemoveHandler(shownKey, events[shownKey]);
                void Invoke(string name, params object[] args) => typeof(MainForm).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, args);
                NotifyIcon? Notification() => (NotifyIcon?)typeof(MainForm).GetField("completionNotification", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form);
                void Check(bool condition, string message) { if (!condition) throw new Exception(message); Console.WriteLine("PASS " + message); }

                Check(Notification() == null, "No notification before process completion");
                Invoke("NotifyCompletion", "Plan listo para revisar", "Prueba: plan listo para aprobar.");
                var notification = Notification()!;
                Check(notification.Visible && notification.Icon != null, "Windows notification created with application icon");
                Invoke("NotifyCompletion", "Informe de Power BI listo", "Prueba: datos verificados y guardados.");
                Check(ReferenceEquals(notification, Notification()), "Second completion reuses tray icon");
                form.Show(); Application.DoEvents();
                form.WindowState = FormWindowState.Minimized; Application.DoEvents();
                Invoke("ShowNotificationWindow"); Application.DoEvents();
                Check(form.Visible && form.WindowState == FormWindowState.Normal, "Notification action restores minimized application");
                using var dialog = new Form { Text = "Review test" };
                bool dialogActivated = false;
                dialog.Activated += (_, _) => dialogActivated = true;
                dialog.Show(form); form.Activate(); dialogActivated = false;
                Invoke("ShowNotificationWindow"); Application.DoEvents();
                Check(dialogActivated || dialog.ContainsFocus, "Notification action activates open review window");
                dialog.Close(); form.Close(); form.Dispose();
                Check(!notification.Visible, "Disposing application removes tray icon");
                Invoke("ShowNotificationWindow");
                Console.WriteLine("PASS Notification action after disposal is harmless");
                Console.WriteLine("RESULT: 7 passed, 0 failed.");
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(30))) { Console.Error.WriteLine("FAIL Notification UI timed out"); return 1; }
        if (failure != null) { Console.Error.WriteLine("FAIL " + failure); return 1; }
        return 0;
    }
}
