namespace PowerBI.IA.UI;

public sealed partial class MainForm
{
    private NotifyIcon? completionNotification;

    private void NotifyCompletion(string title, string message)
    {
        try
        {
            if (completionNotification == null)
            {
                completionNotification = new NotifyIcon
                {
                    Icon = Icon ?? SystemIcons.Information,
                    Text = "Power BI + IA",
                    Visible = true
                };
                completionNotification.BalloonTipClicked += (_, _) => ShowNotificationWindow();
                completionNotification.DoubleClick += (_, _) => ShowNotificationWindow();
                Disposed += (_, _) =>
                {
                    completionNotification.Visible = false;
                    completionNotification.Dispose();
                };
            }
            completionNotification.ShowBalloonTip(10000, title, message, ToolTipIcon.Info);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Notification availability must not interrupt report creation or approval.
            System.Diagnostics.Debug.WriteLine(ex);
        }
    }

    private void ShowNotificationWindow()
    {
        if (IsDisposed) return;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show();
        var target = Application.OpenForms.Cast<Form>().LastOrDefault(form => form.Visible && form.Enabled) ?? this;
        if (target.WindowState == FormWindowState.Minimized) target.WindowState = FormWindowState.Normal;
        target.Activate();
    }
}
