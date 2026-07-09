// Umschaltpunkt Mock ⇄ echtes Backend. Solange die API noch nicht deployt ist,
// läuft die UI gegen den Mock; der Wechsel ist EIN Einzeiler (VITE_API_MODE=real).
import { createMockStore } from './mockStore'
import { createMockTasks } from './mockTasks'
import { createMockAssets } from './mockAssets'
import { createMockProtocols } from './mockProtocols'
import type { CustomersApi } from './types'

export const customersApi: CustomersApi = createMockStore()
export const tasksApi = createMockTasks()
export const assetsApi = createMockAssets()
export const protocolsApi = createMockProtocols(
  (taskId) => tasksApi._info(taskId),
  (taskId, status) => tasksApi._setStatus(taskId, status),
)
// Später: import.meta.env.VITE_API_MODE === 'real' ? createHttpApi() : createMockStore()
