import { API_BASE, ApiError, request } from './client'

export type UserRole = 'user' | 'manager'

export interface User {
  id: string
  email: string
  /** Name shown to other users; the email when the account has no name. */
  displayName: string
  /** True for accounts that sign in through Active Directory. */
  isDirectoryAccount: boolean
  /** True for accounts that sign in through Keycloak. */
  isKeycloakAccount: boolean
  /** Managers see their department's workload. */
  role: UserRole
  /** Has the administration, whatever their role. */
  isAdmin: boolean
  department: string | null
  /** The Proiecte role: given on its own, or implied by being a manager or an administrator. */
  canCreateProjects: boolean
}

/** Who has the pages of a department: its managers, and administrators for every one. */
export const seesTeams = (user: User) => user.isAdmin || user.role === 'manager'

/** What the sign-in screen should offer. */
export interface AuthOptions {
  localRegistration: boolean
  activeDirectory: boolean
  activeDirectoryDomain: string | null
  /** Whether the "sign in with Keycloak" button is offered. */
  keycloak: boolean
  /** The text on that button. */
  keycloakName: string | null
  /** Whether an administrator named in the server's configuration has yet to create their account, with the setup code. */
  adminSetup: boolean
}

export const DEFAULT_AUTH_OPTIONS: AuthOptions = {
  localRegistration: false,
  activeDirectory: false,
  activeDirectoryDomain: null,
  keycloak: false,
  keycloakName: null,
  adminSetup: false,
}

/** Where the browser goes to sign in with Keycloak: the API sends it on to Keycloak and back. */
export const KEYCLOAK_LOGIN_URL = `${API_BASE}/auth/keycloak/login`

const post = (body: object) => ({ method: 'POST', body: JSON.stringify(body) })

export const authApi = {
  options: () => request<AuthOptions>('/auth/options'),
  /** Returns the signed-in user, or null when there is no session. */
  me: async (): Promise<User | null> => {
    try {
      return await request<User>('/auth/me')
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) return null
      throw err
    }
  },
  login: (email: string, password: string) => request<User>('/auth/login', post({ email, password })),
  /** Signs in with an Active Directory account. */
  loginDirectory: (username: string, password: string) =>
    request<User>('/auth/login/directory', post({ username, password })),
  /** Creates a local account. The setup code is only for an administrator named in the server's configuration. */
  register: (email: string, password: string, setupCode?: string) =>
    request<User>('/auth/register', post({ email, password, setupCode })),
  /** Ends the session. For a Keycloak session, returns the address that ends the Keycloak session too. */
  logout: async (): Promise<string | null> => {
    const result = await request<{ logoutUrl: string | null } | undefined>('/auth/logout', { method: 'POST' })
    return result?.logoutUrl ?? null
  },
}
