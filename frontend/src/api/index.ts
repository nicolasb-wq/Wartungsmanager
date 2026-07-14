// Umschaltpunkt Mock ⇄ echtes Backend (A4).
//   VITE_API_MODE=real  → HTTP-Client gegen docs/api-contract.md
//   sonst (default)     → In-Memory-Mock (Entwicklung/Tests/Demo)
// Der Wechsel ist eine ENV-Variable; kein Code-Umbau. Die HTTP-Schicht ist
// typkonform zu denselben Interfaces wie der Mock — Divergenzen fängt tsc.
import { createMockStore } from './mockStore'
import { createMockTasks } from './mockTasks'
import { createMockAssets } from './mockAssets'
import { createMockProtocols } from './mockProtocols'
import { createMockAuth } from './mockAuth'
import { createMockFeed } from './mockFeed'
import {
  createHttpAuth, createHttpCustomers, createHttpTasks, createHttpAssets, createHttpProtocols,
  createHttpFeed,
} from './http/httpApis'
import type { AssetsApi, AuthApi, CustomersApi, FeedApi, ProtocolsApi, TasksApi } from './types'

const useReal = import.meta.env.VITE_API_MODE === 'real'

let authApi: AuthApi
let customersApi: CustomersApi
let tasksApi: TasksApi
let assetsApi: AssetsApi
let protocolsApi: ProtocolsApi
let feedApi: FeedApi

if (useReal) {
  authApi = createHttpAuth()
  customersApi = createHttpCustomers()
  tasksApi = createHttpTasks()
  assetsApi = createHttpAssets()
  protocolsApi = createHttpProtocols()
  feedApi = createHttpFeed()
} else {
  authApi = createMockAuth()
  feedApi = createMockFeed()
  customersApi = createMockStore()
  const mockTasks = createMockTasks()
  tasksApi = mockTasks
  assetsApi = createMockAssets()
  // Mock-only: Protokoll-Mock braucht Glue zum Task-Mock (Backend macht das
  // transaktional server-seitig; im Real-Modus entfällt die Brücke komplett).
  protocolsApi = createMockProtocols(
    (taskId) => mockTasks._info(taskId),
    (taskId, status) => mockTasks._setStatus(taskId, status),
  )
}

export { authApi, customersApi, tasksApi, assetsApi, protocolsApi, feedApi }
