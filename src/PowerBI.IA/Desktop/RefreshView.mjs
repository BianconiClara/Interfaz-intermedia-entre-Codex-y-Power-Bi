import { pathToFileURL } from 'node:url';
let input = '';
for await (const chunk of process.stdin) input += chunk;
const request = JSON.parse(input.replace(/^\uFEFF/, ''));
const { openSession } = await import(pathToFileURL(request.modulePath).href);
const session = await openSession({ pid: String(request.processId), waitMs: 30000 });
try {
  const state = await session.getApplicationState({ waitMs: 30000 });
  if (state.currentFilePath?.toLowerCase() !== request.report.toLowerCase() || state.serverName !== request.server || state.databaseName !== request.database || state.hasUnsavedChanges !== false)
    throw new Error('El informe cambió o tiene cambios pendientes.');
  const result = await session.reload({ reloadModelDefinition: false, waitMs: 30000, settleMs: 750 });
  if (result.result.success !== true) throw new Error('No se pudo actualizar la vista.');
  console.log(JSON.stringify({ ok: true }));
} finally { session.dispose(); }
