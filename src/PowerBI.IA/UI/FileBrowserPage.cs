using PowerBI.IA.Models;
using PowerBI.IA.Services;

namespace PowerBI.IA.UI;

public sealed partial class MainForm
{
    private void FileBrowserPage(string? selectClient = null)
    {
        var page = Page("Archivos", "Guardá los archivos de cada cliente y elegí un Excel para crear su informe.");
        page.Name = "ClientFilesPage";
        if (selectClient != null) page.Controls.Add(Theme.Button("← " + selectClient, (_, _) => ClientDetails(selectClient)));

        ClientFilesService service;
        string? storageClientName = selectClient;
        try
        {
            var legacyLibraryName = selectClient == null || !Directory.Exists(settings.FilesFolder) ? null : ClientNames.Match(selectClient, Directory.EnumerateDirectories(settings.FilesFolder).Select(Path.GetFileName).OfType<string>());
            var report = clients.FirstOrDefault(c => selectClient != null && ClientNames.Normalize(c.Name) == ClientNames.Normalize(selectClient));
            if (selectClient != null && legacyLibraryName == null && report != null)
            {
                // Keep new documents with their client, outside the report's staging/backup boundary.
                service = new ClientFilesService(SafeFiles.Inside(report.HomeFolder, ".powerbi-ia"));
                storageClientName = "Archivos"; service.CreateClient(storageClientName);
            }
            else
            {
                service = new ClientFilesService(settings.FilesFolder);
                storageClientName = legacyLibraryName ?? selectClient;
                if (storageClientName != null) service.CreateClient(storageClientName);
            }
        }
        catch (Exception ex)
        {
            page.Controls.Add(Theme.Text("No pudimos abrir la carpeta de archivos. " + ex.Message));
            page.Controls.Add(Theme.Button("Ir a Configuración", (_, _) => Configuration()));
            return;
        }

        var picker = new ComboBox
        {
            Name = "FilesClientPicker", DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 450, Height = 36, AccessibleName = "Cliente de archivos"
        };
        var newClientButton = Theme.Button("Nuevo cliente", (_, _) => { });
        newClientButton.Visible = selectClient == null;
        if (selectClient == null) page.Controls.Add(Theme.Text("Cliente", 12, true));
        var clientRow = Theme.Row(picker, newClientButton);
        if (selectClient == null) page.Controls.Add(clientRow);

        var uploadButton = Theme.Button("Subir archivo", (_, _) => { }, true);
        var folderButton = Theme.Button("Abrir carpeta", (_, _) => { });
        var refreshButton = Theme.Button("Actualizar", (_, _) => { });
        var openButton = Theme.Button("Abrir archivo", (_, _) => { });
        var parentButton = Theme.Button("Carpeta anterior", (_, _) => { });
        var cancelButton = Theme.Button("Cancelar carga", (_, _) => { });
        cancelButton.Visible = false;
        var toolbar = Theme.Row(uploadButton, openButton, folderButton, refreshButton, parentButton, cancelButton);
        page.Controls.Add(toolbar);

        var breadcrumb = Theme.Text("Elegí o creá un cliente para empezar.", 11, true);
        breadcrumb.Name = "ClientFilesBreadcrumb";
        page.Controls.Add(breadcrumb);
        var folderPath = new TextBox
        {
            Name = "ClientFilesCurrentPath", ReadOnly = true, BorderStyle = BorderStyle.None,
            BackColor = Theme.Background, ForeColor = Theme.Muted, Width = 860,
            AccessibleName = "Carpeta actual", Margin = new Padding(0, 0, 0, 12)
        };
        page.Controls.Add(folderPath);

        var grid = new DataGridView
        {
            Name = "ClientFilesGrid", Width = 860, Height = 315,
            ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false, AutoGenerateColumns = false,
            MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            RowHeadersVisible = false, BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = ColorTranslator.FromHtml("#EDF0F5"),
            EnableHeadersVisualStyles = false, AccessibleName = "Archivos del cliente"
        };
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight = 36;
        grid.ColumnHeadersDefaultCellStyle.BackColor = ColorTranslator.FromHtml("#EDF0F5");
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.Ink;
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        grid.DefaultCellStyle.ForeColor = Theme.Ink;
        grid.DefaultCellStyle.SelectionBackColor = ColorTranslator.FromHtml("#E9EEFF");
        grid.DefaultCellStyle.SelectionForeColor = Theme.Ink;
        grid.DefaultCellStyle.Padding = new Padding(7, 3, 7, 3);
        grid.RowTemplate.Height = 34;
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileName", HeaderText = "Nombre", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 180 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileOrigin", HeaderText = "Informe / ubicación", Width = 270 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileType", HeaderText = "Tipo", Width = 100 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileSize", HeaderText = "Tamaño", Width = 100 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "FileModified", HeaderText = "Modificado", Width = 165 });
        page.Controls.Add(grid);

        var status = Theme.Text("", 10);
        status.Name = "ClientFilesStatus";
        page.Controls.Add(status);
        var excelButton = Theme.Button("Usar Excel para crear informe", (_, _) => { }, true);
        excelButton.Enabled = false;
        page.Controls.Add(excelButton);
        page.Controls.Add(Theme.Text("Se muestran los archivos subidos y los Excel y Power BI de los informes del cliente.\nDoble clic para abrir. Los archivos vinculados conservan su ubicación original.", 9));

        string? currentClient = null;
        var relativeFolder = "";
        var changingPicker = false;
        var busy = false;
        FileSystemWatcher? currentWatcher = null;
        FileSystemWatcher? parentWatcher = null;
        FileSystemWatcher? clientsWatcher = null;
        var linkedWatchers = new List<FileSystemWatcher>();
        var linkedFiles = new Dictionary<string, ClientLinkedFile>(StringComparer.OrdinalIgnoreCase);
        CancellationTokenSource? activeUpload = null;
        var debounce = new System.Windows.Forms.Timer { Interval = 400 };

        ClientFileEntry? CurrentEntry() => grid.SelectedRows.Count == 1 ? grid.SelectedRows[0].Tag as ClientFileEntry : null;

        void UpdateActions()
        {
            if (page.IsDisposed) return;
            var hasClient = currentClient != null;
            picker.Enabled = !busy;
            newClientButton.Enabled = !busy;
            uploadButton.Enabled = folderButton.Enabled = hasClient && !busy;
            refreshButton.Enabled = !busy;
            parentButton.Enabled = hasClient && !busy && relativeFolder.Length > 0;
            var entry = CurrentEntry();
            openButton.Enabled = !busy && entry is { IsFolder: false } && Path.GetExtension(entry.Name).ToLowerInvariant() is ".xlsx" or ".xls" or ".pbip" or ".pbix";
            excelButton.Enabled = !busy && entry is { IsFolder: false } && Path.GetExtension(entry.Name).Equals(".xlsx", StringComparison.OrdinalIgnoreCase);
        }

        void StopCurrentWatcher()
        {
            currentWatcher?.Dispose();
            currentWatcher = null;
            parentWatcher?.Dispose();
            parentWatcher = null;
            foreach (var watcher in linkedWatchers) watcher.Dispose();
            linkedWatchers.Clear();
        }

        void QueueRefresh()
        {
            if (page.IsDisposed || page.Disposing || !page.IsHandleCreated) return;
            try
            {
                page.BeginInvoke((MethodInvoker)(() =>
                {
                    if (page.IsDisposed || busy) return;
                    debounce.Stop();
                    debounce.Start();
                }));
            }
            catch (InvalidOperationException) { /* The page may have closed between the checks. */ }
        }

        FileSystemWatcher Watch(string folder)
        {
            var watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            watcher.Created += (_, _) => QueueRefresh();
            watcher.Deleted += (_, _) => QueueRefresh();
            watcher.Changed += (_, _) => QueueRefresh();
            watcher.Renamed += (_, _) => QueueRefresh();
            watcher.Error += (_, _) => QueueRefresh();
            watcher.EnableRaisingEvents = true;
            return watcher;
        }

        void LoadClients(string? preferred)
        {
            var names = service.ListClients().Select(folder => folder.Name).Where(name => storageClientName == null || ClientNames.Normalize(name) == ClientNames.Normalize(storageClientName)).ToArray();
            var previous = currentClient;
            changingPicker = true;
            picker.BeginUpdate();
            try
            {
                picker.Items.Clear();
                picker.Items.AddRange(names);
                var choice = names.FirstOrDefault(name => name.Equals(preferred, StringComparison.OrdinalIgnoreCase)) ?? names.FirstOrDefault();
                picker.SelectedIndex = choice == null ? -1 : Array.IndexOf(names, choice);
                currentClient = choice;
            }
            finally { picker.EndUpdate(); changingPicker = false; }
            if (!string.Equals(previous, currentClient, StringComparison.OrdinalIgnoreCase)) relativeFolder = "";
        }

        static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024d:N1} KB";
            if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024d * 1024):N1} MB";
            return $"{bytes / (1024d * 1024 * 1024):N1} GB";
        }

        void RefreshListing(string? note = null)
        {
            if (page.IsDisposed || busy) return;
            debounce.Stop();
            StopCurrentWatcher();
            var preservePath = CurrentEntry()?.FullPath;
            try
            {
                LoadClients(currentClient);
                grid.Rows.Clear();
                if (currentClient == null)
                {
                    folderPath.Text = settings.FilesFolder;
                    breadcrumb.Text = "Todavía no hay clientes con archivos.";
                    status.Text = "Pulsá Nuevo cliente para crear su carpeta.";
                    UpdateActions();
                    return;
                }

                string path;
                try { path = service.GetFolder(currentClient, relativeFolder); }
                catch (DirectoryNotFoundException)
                {
                    relativeFolder = "";
                    path = service.GetFolder(currentClient);
                    note = "La carpeta anterior ya no está disponible. Volvimos a la carpeta del cliente.";
                }
                var entries = service.ListEntries(currentClient, relativeFolder).ToList();
                linkedFiles.Clear();
                if (relativeFolder.Length == 0)
                {
                    foreach (var linked in ClientReportFilesService.List(selectClient ?? currentClient, clients, excelReports))
                    {
                        linkedFiles[linked.File.FullPath] = linked;
                        if (!entries.Any(e => e.FullPath.Equals(linked.File.FullPath, StringComparison.OrdinalIgnoreCase))) entries.Add(linked.File);
                    }
                }
                folderPath.Text = linkedFiles.Count > 0 ? "Archivos subidos y archivos vinculados a los informes del cliente" : path;
                breadcrumb.Text = (selectClient ?? currentClient) + (relativeFolder.Length > 0 ? "  /  " + relativeFolder.Replace(Path.DirectorySeparatorChar, '/') : "  /  Archivos");
                foreach (var entry in entries.OrderByDescending(e => e.IsFolder).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var index = grid.Rows.Add((entry.IsFolder ? "▸  " : "") + entry.Name,
                        linkedFiles.TryGetValue(entry.FullPath, out var linked) ? linked.Origin : "Archivos subidos",
                        entry.IsFolder ? "Carpeta" : Path.GetExtension(entry.Name).TrimStart('.').ToUpperInvariant(),
                        entry.IsFolder ? "" : FormatSize(entry.Size), entry.Modified.ToString("g"));
                    grid.Rows[index].Tag = entry;
                }
                grid.ClearSelection();
                if (preservePath != null)
                    foreach (DataGridViewRow row in grid.Rows)
                        if (row.Tag is ClientFileEntry entry && entry.FullPath.Equals(preservePath, StringComparison.OrdinalIgnoreCase))
                        {
                            row.Selected = true;
                            grid.CurrentCell = row.Cells[0];
                            break;
                        }
                status.Text = note ?? (entries.Count == 0 ? "Esta carpeta está vacía. Agregá archivos con Subir archivo o desde el Explorador." : $"{entries.Count} elementos · Seleccioná un .xlsx para crear un informe.");
                currentWatcher = Watch(path);
                foreach (var linkedFolder in linkedFiles.Keys.Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Where(p => !p.Equals(path, StringComparison.OrdinalIgnoreCase)))
                {
                    try { SafeFiles.NoLink(linkedFolder); linkedWatchers.Add(Watch(linkedFolder)); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
                }
                var parentPath = Path.GetDirectoryName(path);
                if (parentPath != null && !parentPath.Equals(service.Root, StringComparison.OrdinalIgnoreCase))
                    parentWatcher = Watch(parentPath);
            }
            catch (Exception ex)
            {
                grid.Rows.Clear();
                status.Text = "No pudimos actualizar la carpeta. " + ex.Message;
                folderPath.Text = "";
            }
            UpdateActions();
        }

        picker.SelectedIndexChanged += (_, _) =>
        {
            if (changingPicker || busy) return;
            currentClient = picker.SelectedItem as string;
            relativeFolder = "";
            RefreshListing();
        };
        grid.SelectionChanged += (_, _) => UpdateActions();
        void OpenEntry()
        {
            if (busy || running || CurrentEntry() is not { } entry) return;
            if (entry.IsFolder) { relativeFolder = entry.RelativePath; RefreshListing(); return; }
            Guard(() =>
            {
                SafeFiles.NoLink(entry.FullPath);
                if (!File.Exists(entry.FullPath)) throw new IOException("El archivo ya no está disponible. Actualizá la lista.");
                var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
                if (extension is ".pbip" or ".pbix")
                {
                    var report = linkedFiles.TryGetValue(entry.FullPath, out var linked)
                        ? clients.FirstOrDefault(c => c.Id == linked.ReportId)
                        : clients.FirstOrDefault(c => c.ProjectPath.Equals(entry.FullPath, StringComparison.OrdinalIgnoreCase));
                    if (report == null) throw new IOException("Agregá este informe al cliente desde Mis clientes para abrirlo desde la app.");
                    OpenClientReport(report);
                }
                else if (extension is ".xlsx" or ".xls")
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(entry.FullPath) { UseShellExecute = true });
            });
        }
        openButton.Click += (_, _) => OpenEntry();
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0) OpenEntry();
        };
        grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || busy || CurrentEntry() == null) return;
            e.Handled = true;
            OpenEntry();
        };
        parentButton.Click += (_, _) =>
        {
            relativeFolder = Path.GetDirectoryName(relativeFolder) ?? "";
            RefreshListing();
        };
        refreshButton.Click += (_, _) => RefreshListing();
        folderButton.Click += (_, _) => Guard(() =>
        {
            if (currentClient != null)
            {
                if (CurrentEntry() is { } entry && linkedFiles.ContainsKey(entry.FullPath))
                { SafeFiles.NoLink(entry.FullPath); EnvironmentChecker.OpenFolder(Path.GetDirectoryName(entry.FullPath)!); }
                else EnvironmentChecker.OpenFolder(service.GetFolder(currentClient, relativeFolder));
            }
        });
        newClientButton.Click += (_, _) =>
        {
            var name = Dialogs.Ask(this, "Nuevo cliente", "¿Cómo se llama el cliente?");
            if (name == null) return;
            try
            {
                service.CreateClient(name);
                LoadClients(name.Trim());
                relativeFolder = "";
                RefreshListing("Carpeta lista. Ya podés subir los archivos del cliente.");
            }
            catch (Exception ex) { Error(ex); }
        };
        uploadButton.Click += async (_, _) =>
        {
            if (busy || running || currentClient == null) return;
            using var dialog = new OpenFileDialog
            {
                Title = "Elegí los archivos que querés copiar", Multiselect = true,
                Filter = "Archivos de datos|*.xlsx;*.xls;*.csv;*.txt|Todos los archivos|*.*"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            busy = true;
            running = true;
            var uploadCancellation = new CancellationTokenSource();
            activeUpload = uploadCancellation;
            cancelButton.Visible = true;
            status.Text = "Copiando archivos… Los originales se conservan.";
            UpdateActions();
            string message;
            try
            {
                var copied = await service.UploadAsync(currentClient, dialog.FileNames, relativeFolder, uploadCancellation.Token);
                message = copied.Count == 1 ? "Archivo agregado: " + Path.GetFileName(copied[0]) + ". Seleccioná el Excel para crear un informe." : $"Se agregaron {copied.Count} archivos. Si un nombre ya existía, se conservó con un nombre nuevo.";
            }
            catch (OperationCanceledException) { message = "Carga cancelada. Los archivos que ya se copiaron se conservan."; }
            catch (Exception ex) { message = "No se completó la carga. " + ex.Message; }
            finally
            {
                uploadCancellation.Dispose();
                activeUpload = null;
                busy = false;
                running = false;
                if (!page.IsDisposed) cancelButton.Visible = false;
            }
            if (!page.IsDisposed) RefreshListing(message);
        };
        cancelButton.Click += (_, _) => activeUpload?.Cancel();
        excelButton.Click += async (_, _) =>
        {
            var entry = CurrentEntry();
            if (busy || running || currentClient == null || entry is not { IsFolder: false } || !Path.GetExtension(entry.Name).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)) return;
            busy = true;
            UpdateActions();
            try
            {
                // Revalidate the current folder and existence after selection: an
                // Explorer action may have moved the file since the last refresh.
                service.GetFolder(currentClient, relativeFolder);
                SafeFiles.NoLink(entry.FullPath);
                if (!File.Exists(entry.FullPath)) throw new IOException("El archivo ya no está en esta carpeta. Actualizá la lista y elegilo otra vez.");
                await UseClientExcelFileAsync(selectClient ?? currentClient, entry.FullPath);
            }
            catch (Exception ex) { if (!page.IsDisposed) Error(ex); }
            finally { busy = false; if (!page.IsDisposed) UpdateActions(); }
        };

        debounce.Tick += (_, _) => RefreshListing();
        page.Disposed += (_, _) =>
        {
            activeUpload?.Cancel();
            debounce.Stop();
            debounce.Dispose();
            StopCurrentWatcher();
            clientsWatcher?.Dispose();
        };
        void AdjustSize()
        {
            var width = Math.Max(260, page.ClientSize.Width - page.Padding.Horizontal - 18);
            grid.Width = folderPath.Width = Math.Min(width, 1300);
            clientRow.MaximumSize = toolbar.MaximumSize = new Size(width, 0);
            picker.Width = Math.Min(450, Math.Max(260, width - 170));
            grid.Height = Math.Max(150, Math.Min(280, page.ClientSize.Height - 550));
            breadcrumb.MaximumSize = status.MaximumSize = new Size(width, 0);
        }
        page.SizeChanged += (_, _) => AdjustSize();
        try
        {
            LoadClients(storageClientName ?? selected?.Name);
            RefreshListing();
            clientsWatcher = Watch(service.Root);
        }
        catch (Exception ex) { status.Text = "No pudimos abrir la carpeta de archivos. " + ex.Message; UpdateActions(); }
        AdjustSize();
    }
}
