using PowerBI.IA.Models;

internal static class ExcelPlanStatusTests
{
    public static async Task RunAsync(Func<string, Func<Task>, Task> test, Action<bool> assert)
    {
        Task Sync(Action body) { body(); return Task.CompletedTask; }

        await test("Estado de propuesta: listo con texto visible y CRLF", () => Sync(() =>
        {
            var result = ExcelPlanStatus.Parse("Dos páginas con indicadores reales.\r\n\r\nRESULTADO_PLAN: LISTO\r\n");
            assert(result.Ready && result.MarkerPresent && result.State == "Ready");
            assert(result.VisibleText == "Dos páginas con indicadores reales.");
            assert(!result.VisibleText.Contains("RESULTADO_PLAN", StringComparison.Ordinal));
        }));
        await test("Estado de propuesta: bloqueo conserva explicación sin autorizar construcción", () => Sync(() =>
        {
            var text = "La lectura completa del libro es el impedimento pendiente.";
            var result = ExcelPlanStatus.Parse(text + "\nRESULTADO_PLAN: DATOS_INSUFICIENTES");
            assert(!result.Ready && result.MarkerPresent && result.State == "Blocked");
            assert(result.VisibleText == text); assert(result.Explanation.Contains("reintentá", StringComparison.OrdinalIgnoreCase));
        }));
        await test("Estado de propuesta: sin marcador no infiere listo desde la prosa", () => Sync(() =>
        {
            var result = ExcelPlanStatus.Parse("El informe está listo para crear según esta propuesta.");
            assert(!result.Ready && !result.MarkerPresent && result.State == "MissingStatus");
            assert(result.VisibleText == "El informe está listo para crear según esta propuesta.");
        }));
        await test("Estado de propuesta: marcador aislado no habilita crear", () => Sync(() =>
        {
            foreach (var text in new[] { "RESULTADO_PLAN: LISTO", "\n `RESULTADO_PLAN: LISTO` \n", "```text\nRESULTADO_PLAN: LISTO\n```" })
            {
                var result = ExcelPlanStatus.Parse(text);
                assert(!result.Ready && result.MarkerPresent && result.VisibleText.Length == 0);
            }
        }));
        await test("Estado de propuesta: texto después del marcador no cuenta como estado final", () => Sync(() =>
        {
            var result = ExcelPlanStatus.Parse("Propuesta.\nRESULTADO_PLAN: LISTO\nQueda una comprobación pendiente.");
            assert(!result.Ready && !result.MarkerPresent);
        }));
        await test("Estado de propuesta: backticks de una línea se aceptan", () => Sync(() =>
        {
            var result = ExcelPlanStatus.Parse("Propuesta de dos páginas.\n`RESULTADO_PLAN: LISTO`");
            assert(result.Ready && result.VisibleText == "Propuesta de dos páginas.");
            var blocked = ExcelPlanStatus.Parse("Falta una hoja.\n`RESULTADO_PLAN: DATOS_INSUFICIENTES`");
            assert(!blocked.Ready && blocked.MarkerPresent && blocked.VisibleText == "Falta una hoja.");
        }));
        await test("Estado de propuesta: bloque markdown final de una línea se acepta", () => Sync(() =>
        {
            foreach (var language in new[] { "", "text", "txt", "plaintext" })
            {
                var result = ExcelPlanStatus.Parse("Propuesta de dos páginas.\n\n```" + language + "\r\nRESULTADO_PLAN: LISTO\r\n```");
                assert(result.Ready && result.VisibleText == "Propuesta de dos páginas.");
            }
        }));
        await test("Estado de propuesta: bloques con contenido extra o cierre suelto no habilitan", () => Sync(() =>
        {
            foreach (var text in new[]
            {
                "Propuesta.\n```text\nRESULTADO_PLAN: LISTO\nTexto extra\n```",
                "Propuesta.\nRESULTADO_PLAN: LISTO\n```",
                "Propuesta.\n```json\nRESULTADO_PLAN: LISTO\n```"
            }) assert(!ExcelPlanStatus.Parse(text).Ready);
        }));
        await test("Estado de propuesta: estados múltiples o contradictorios se bloquean", () => Sync(() =>
        {
            foreach (var text in new[]
            {
                "Propuesta.\nRESULTADO_PLAN: DATOS_INSUFICIENTES\nRESULTADO_PLAN: LISTO",
                "Propuesta.\nRESULTADO_PLAN: LISTO\nRESULTADO_PLAN: LISTO"
            })
            {
                var result = ExcelPlanStatus.Parse(text);
                assert(!result.Ready && result.MarkerPresent && result.State == "Blocked");
            }
        }));
        await test("Estado de propuesta: mención dentro de una frase o estado desconocido se bloquean", () => Sync(() =>
        {
            foreach (var text in new[] { "Propuesta que menciona RESULTADO_PLAN: LISTO", "Propuesta.\nRESULTADO_PLAN: QUIZAS", "Propuesta.\nRESULTADO_PLAN: listo" })
                assert(!ExcelPlanStatus.Parse(text).Ready);
        }));
        await test("Estado de propuesta: entrada vacía es recuperable y no habilita", () => Sync(() =>
        {
            foreach (var text in new string?[] { null, "", " \r\n " })
            {
                var result = ExcelPlanStatus.Parse(text);
                assert(!result.Ready && !result.MarkerPresent && result.VisibleText == "" && result.Explanation.Length > 0);
            }
        }));
    }
}
