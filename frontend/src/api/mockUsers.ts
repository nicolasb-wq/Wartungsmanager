// AP 2.x: Mock der Benutzerverwaltung (Demo-/Mock-Modus). Der eingeloggte Nutzer
// gilt als Admin (Chef), damit die Benutzerverwaltung im Demo sichtbar ist. Die
// echte Rollen-/RLS-/Passwortlogik steckt im Backend und wird im Real-Modus gefahren.
import type { Me, MeApi, UserInput, UserRole, UsersApi, UserRow } from './types'

const ADMIN_ID = '00000000-0000-0000-0000-0000000000a1'

export function createMockMe(): MeApi {
  return {
    async get(): Promise<Me> {
      return {
        id: ADMIN_ID, email: 'chef@demo-betrieb.de', displayName: 'Chef (Demo)',
        role: 'admin', organizationId: '00000000-0000-0000-0000-0000000000b1',
        orgName: 'Demo-Betrieb', externalMailTestMode: true,
      }
    },
  }
}

export function createMockUsers(): UsersApi {
  const users: UserRow[] = [
    { id: ADMIN_ID, email: 'chef@demo-betrieb.de', displayName: 'Chef (Demo)', role: 'admin', isActive: true },
    { id: crypto.randomUUID(), email: 'meyer@demo-betrieb.de', displayName: 'Thomas Meyer', role: 'technician', isActive: true },
    { id: crypto.randomUUID(), email: 'buero@demo-betrieb.de', displayName: 'Sabine Büro', role: 'office', isActive: true },
  ]
  const clone = () => users.map((u) => ({ ...u }))
  return {
    async list() { return clone() },
    async create(input: UserInput) {
      if (users.some((u) => u.email.toLowerCase() === input.email.toLowerCase()))
        throw new Error('Für diese E-Mail existiert bereits ein Konto.')
      const u: UserRow = {
        id: crypto.randomUUID(), email: input.email,
        displayName: input.displayName, role: input.role, isActive: true,
      }
      users.push(u)
      return { ...u }
    },
    async update(id, patch: { displayName: string; role: UserRole; isActive: boolean }) {
      const u = users.find((x) => x.id === id)
      if (!u) throw new Error('Benutzer nicht gefunden.')
      if (id === ADMIN_ID && (patch.role !== 'admin' || !patch.isActive))
        throw new Error('Du kannst dir nicht selbst die Admin-Rolle entziehen oder dich deaktivieren.')
      u.displayName = patch.displayName; u.role = patch.role; u.isActive = patch.isActive
      return { ...u }
    },
    async setPassword(id) {
      if (!users.some((x) => x.id === id)) throw new Error('Benutzer nicht gefunden.')
    },
  }
}
