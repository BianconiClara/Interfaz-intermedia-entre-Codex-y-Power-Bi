using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PowerBI.IA.Models;

namespace PowerBI.IA.Services;

/// <summary>Builds a new, approved report in isolated, independently checked phases.</summary>
public sealed class ExcelReportBuildService(string? promptFolder = null)
{
    public async Task<CodexResult> ExecuteAsync(ICodexService codex, string executable, Client client,
        string workingFolder, string userRequest, string skillsFolder, ExcelPromptContext context,
        IProgress<string> progress, CancellationToken ct, bool reusePreparedModel = false)
    {
        ArgumentNullException.ThrowIfNull(codex);
        ct.ThrowIfCancellationRequested();
        var working = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workingFolder));
        var original = Path.TrimEndingDirectorySeparator(Path.GetFullPath(client.Folder));
        if (working.Equals(original, StringComparison.OrdinalIgnoreCase) || working.StartsWith(original + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("La construcción necesita una copia de trabajo fuera del proyecto original.");
        if (!ExcelReportActions.IsPlanReady(context.ApprovedPlan)) throw new IOException("Falta un plan listo que el usuario haya aprobado antes de construir.");
        SafeFiles.NoLink(working);
        var stagedProject = client with { ProjectPath = SafeFiles.Inside(working, Path.GetFileName(client.ProjectPath)) };
        ProjectService.Validate(stagedProject);
        var stagedExcel = SafeFiles.Inside(working, Path.GetRelativePath(working, context.StagedDataPath));
        var agents = SafeFiles.Inside(working, "AGENTS.md");
        var protectedHashes = await Task.Run(() => new Dictionary<string, string?>
        {
            [stagedExcel] = ExistingHash(stagedExcel), [agents] = ExistingHash(agents)
        }, ct);
        if (protectedHashes[stagedExcel] == null || !protectedHashes[stagedExcel]!.Equals(context.SourceSha256, StringComparison.OrdinalIgnoreCase))
            throw new IOException("La copia del Excel no coincide con el archivo que aprobaste.");

        var templates = new PromptTemplates(promptFolder ?? Path.Combine(AppContext.BaseDirectory, "Prompts"));
        var answers = new List<string>();
        var initialModel = await Task.Run(() => Snapshot(working, ".SemanticModel", p => Path.GetExtension(p).Equals(".tmdl", StringComparison.OrdinalIgnoreCase)), ct);
        var initialReport = await Task.Run(() => Snapshot(working, ".Report"), ct);

        async Task<CodexResult> Run(string key, string title)
        {
            ct.ThrowIfCancellationRequested(); progress.Report(title + "…");
            var action = new ActionSpec(key, title, title, true);
            var basePrompt = templates.Render(action, client, working, userRequest, skillsFolder, context);
            var prompt = basePrompt;
            CodexResult response;
            for (int attempt = 1; ; attempt++)
            {
            var beforeAttempt = await Task.Run(() => Snapshot(working, key == "BuildExcelModel" ? ".SemanticModel" : ".Report"), ct);
            try { response = await codex.ExecuteAsync(executable, working, prompt, true, new PhaseProgress(progress, title), ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw PhaseFailure(title, "No se pudo completar la ejecución: " + ex.Message, null, ex); }
            ct.ThrowIfCancellationRequested();
            var safeAnswer = CodexEvents.Redact(response.Answer ?? "");
            answers.Add(title + Environment.NewLine + safeAnswer);
            if (response.Failed || response.ExitCode != 0 || string.IsNullOrWhiteSpace(safeAnswer))
                throw PhaseFailure(title, "Codex terminó sin completar esta etapa (código " + response.ExitCode + ").", safeAnswer);
            if (Regex.IsMatch(safeAnswer.Trim(), @"(?:^|\r?\n)[ \t]*RESULTADO_ETAPA:[ \t]*BLOQUEADA[ \t]*$", RegexOptions.CultureInvariant))
                throw PhaseFailure(title, "Codex informó un impedimento en esta etapa.", safeAnswer);
            await Task.Run(() =>
            {
                foreach (var (path, hash) in protectedHashes)
                    if (!string.Equals(ExistingHash(path), hash, StringComparison.OrdinalIgnoreCase))
                        throw PhaseFailure(title, "La etapa cambió el Excel o las instrucciones protegidas del proyecto.", safeAnswer);
            }, ct);
            var needsContinuation = Regex.IsMatch(safeAnswer.Trim(), @"(?:^|\r?\n)[ \t]*RESULTADO_ETAPA:[ \t]*CONTINUAR[ \t]*$", RegexOptions.CultureInvariant);
            if (!needsContinuation) return response;
            var afterAttempt = await Task.Run(() => Snapshot(working, key == "BuildExcelModel" ? ".SemanticModel" : ".Report"), ct);
            if (!Changed(beforeAttempt, afterAttempt) || attempt >= 2)
                throw PhaseFailure(title, "Se conservó el trabajo parcial, pero esta etapa todavía no quedó terminada. No se aplicará al cliente.", safeAnswer);
            progress.Report(title + " · completando los elementos pendientes…");
            prompt = basePrompt + "\n\nCONTINUACIÓN DE LA MISMA ETAPA YA AUTORIZADA. La aplicación comprobó cambios reales en la copia. Leé lo ya guardado y completá los elementos pendientes del plan, sin recrear el proyecto ni pedir otra aprobación. No declares BLOQUEADA solo por trabajo todavía sin implementar: continuá. Si necesitás otra ronda después de guardar progreso, usá RESULTADO_ETAPA: CONTINUAR.\n<resultado_anterior_para_continuar>\n" + safeAnswer + "\n</resultado_anterior_para_continuar>";
            }
        }

        var modelResponse = reusePreparedModel
            ? new CodexResult(0, "Se retoma el modelo previamente guardado en esta copia; se vuelve a comprobar su conexión y diferencia respecto del original.", false)
            : await Run("BuildExcelModel", "Preparando datos y medidas");
        if (reusePreparedModel)
        {
            initialModel = await Task.Run(() => Snapshot(original, ".SemanticModel", p => Path.GetExtension(p).Equals(".tmdl", StringComparison.OrdinalIgnoreCase)), ct);
            answers.Add(modelResponse.Answer);
        }
        await Task.Run(() =>
        {
            var after = Snapshot(working, ".SemanticModel", p => Path.GetExtension(p).Equals(".tmdl", StringComparison.OrdinalIgnoreCase));
            if (after.Count == 0 || !Changed(initialModel, after))
                throw PhaseFailure("Preparando datos y medidas", "No se guardaron cambios reales en el modelo. No se continuará con las páginas.", modelResponse.Answer);
            var finalLiteral = "\"" + Path.GetFullPath(context.FinalDataPath).Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
            var filePattern = @"\bFile\s*\.\s*Contents\s*\(\s*" + Regex.Escape(finalLiteral) + @"\s*\)";
            var source = StripComments(string.Join("\n", after.Keys.Select(p => File.ReadAllText(SafeFiles.Inside(working, p)))));
            if (!Regex.IsMatch(source, filePattern, RegexOptions.CultureInvariant))
                throw PhaseFailure("Preparando datos y medidas", "El modelo todavía no tiene la conexión directa al Excel definitivo del cliente.", modelResponse.Answer);
        }, ct);

        var pagesResponse = await Run("BuildExcelPages", "Diseñando las páginas del informe");
        await Task.Run(() =>
        {
            var after = Snapshot(working, ".Report");
            var pages = after.Keys.Where(p => Path.GetFileName(p).Equals("page.json", StringComparison.OrdinalIgnoreCase)).ToArray();
            var visuals = after.Keys.Where(p => Path.GetFileName(p).Equals("visual.json", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (!Changed(initialReport, after) || pages.Length == 0 || visuals.Length == 0
                || !pages.Concat(visuals).Any(p => !initialReport.TryGetValue(p, out var hash) || hash != after[p]))
                throw PhaseFailure("Diseñando las páginas del informe", "No se guardaron páginas y gráficos nuevos o modificados. La plantilla no se tratará como un informe terminado.", pagesResponse.Answer);
            foreach (var file in pages.Concat(visuals))
            {
                try
                {
                    using var json = JsonDocument.Parse(File.ReadAllText(SafeFiles.Inside(working, file)));
                    if (json.RootElement.ValueKind != JsonValueKind.Object) throw PhaseFailure("Diseñando las páginas del informe", "Una página o gráfico no tiene estructura JSON válida.", pagesResponse.Answer);
                }
                catch (JsonException ex) { throw PhaseFailure("Diseñando las páginas del informe", "Una página o gráfico no tiene estructura JSON válida: " + ex.Message, pagesResponse.Answer, ex); }
            }
        }, ct);

        var final = await Run("BuildExcelReport", "Revisando el informe creado");
        return new CodexResult(final.ExitCode, string.Join(Environment.NewLine + Environment.NewLine, answers), final.Failed);
    }

    private static string? ExistingHash(string file)
    {
        SafeFiles.NoLink(file); return File.Exists(file) ? SafeFiles.Hash(file) : null;
    }
    private sealed class PhaseProgress(IProgress<string> target, string title) : IProgress<string>
    {
        public void Report(string value) => target.Report(value.StartsWith("stdout:") || value.StartsWith("stderr:") ? value : title + " · " + value);
    }
    private static Dictionary<string, string> Snapshot(string root, string suffix, Func<string, bool>? predicate = null) =>
        SafeFiles.Files(root).Where(p => Path.GetRelativePath(root, p).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) && (predicate == null || predicate(p)))
            .ToDictionary(p => Path.GetRelativePath(root, p), SafeFiles.Hash, StringComparer.OrdinalIgnoreCase);
    private static bool Changed(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after) =>
        before.Count != after.Count || after.Any(p => !before.TryGetValue(p.Key, out var hash) || hash != p.Value);
    private static IOException PhaseFailure(string phase, string reason, string? answer, Exception? inner = null) =>
        new(CodexEvents.Redact("Etapa: " + phase + ".\n" + reason + (string.IsNullOrWhiteSpace(answer) ? "" : "\n\nRespuesta de Codex:\n" + answer)), inner);

    private static string StripComments(string text)
    {
        var result = new StringBuilder(text.Length); bool quoted = false, line = false; int block = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i], next = i + 1 < text.Length ? text[i + 1] : '\0';
            if (line) { if (c is '\r' or '\n') { line = false; result.Append(c); } continue; }
            if (block > 0) { if (c == '/' && next == '*') { block++; i++; } else if (c == '*' && next == '/') { block--; i++; result.Append(' '); } else if (c is '\r' or '\n') result.Append(c); continue; }
            if (quoted) { result.Append(c); if (c == '"') { if (next == '"') { result.Append(next); i++; } else quoted = false; } continue; }
            if (c == '/' && next == '/') { line = true; i++; continue; }
            if (c == '/' && next == '*') { block = 1; i++; result.Append(' '); continue; }
            result.Append(c); if (c == '"') quoted = true;
        }
        return result.ToString();
    }
}
