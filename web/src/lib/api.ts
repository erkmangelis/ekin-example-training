import type { DemoVisit } from './types';

// Bearer tokens from Ekin's Identity endpoints, kept for this tab only, refreshed when they run out.
// Requests that belong to a company name it in X-Organization-Id, which is how the API picks the
// company's own database.

export class ApiError extends Error {
  constructor(public status: number, public title: string, message: string, public errors?: Record<string, string[]>) {
    super(message);
  }
}

interface Tokens { accessToken: string; refreshToken: string; expiresAt: number }

const TOKENS = 'training.tokens';
const COMPANY = 'training.company';
const VISIT = 'training.visit';

let tokens: Tokens | null = JSON.parse(sessionStorage.getItem(TOKENS) ?? 'null');
let refreshing: Promise<void> | null = null;
const listeners = new Set<() => void>();

export const session = {
  signedIn: () => tokens !== null,
  company: () => sessionStorage.getItem(COMPANY),
  setCompany(id: string) {
    sessionStorage.setItem(COMPANY, id);
    listeners.forEach((listener) => listener());
  },
  subscribe(listener: () => void) {
    listeners.add(listener);
    return () => listeners.delete(listener);
  },
  signOut() {
    tokens = null;
    sessionStorage.removeItem(TOKENS);
    sessionStorage.removeItem(COMPANY);
    listeners.forEach((listener) => listener());
  },
};

export function demoVisit(): DemoVisit | null {
  const visit = JSON.parse(sessionStorage.getItem(VISIT) ?? 'null') as DemoVisit | null;
  return visit && new Date(visit.expiresAt).getTime() > Date.now() ? visit : null;
}

export async function startDemoVisit(): Promise<DemoVisit | null> {
  const existing = demoVisit();
  if (existing) return existing;
  const response = await fetch('/v1/demo/visits', { method: 'POST' });
  if (response.status === 404) return null; // not a demo
  if (!response.ok) throw await problem(response);
  const visit = (await response.json()) as DemoVisit;
  sessionStorage.setItem(VISIT, JSON.stringify(visit));
  return visit;
}

function store(value: { accessToken: string; refreshToken: string; expiresIn: number }) {
  tokens = { accessToken: value.accessToken, refreshToken: value.refreshToken, expiresAt: Date.now() + (value.expiresIn - 60) * 1000 };
  sessionStorage.setItem(TOKENS, JSON.stringify(tokens));
}

export async function signIn(email: string, password: string) {
  const response = await fetch('/v1/auth/login', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email, password }),
  });
  if (!response.ok) throw await problem(response);
  store(await response.json());
  listeners.forEach((listener) => listener());
}

async function refresh() {
  if (!tokens) return;
  refreshing ??= (async () => {
    const response = await fetch('/v1/auth/refresh', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken: tokens!.refreshToken }),
    });
    if (!response.ok) {
      session.signOut();
      throw new ApiError(401, 'Signed out', 'Your session ended. Sign in again.');
    }
    store(await response.json());
  })().finally(() => { refreshing = null; });
  await refreshing;
}

async function problem(response: Response): Promise<ApiError> {
  try {
    const body = await response.json();
    const errors = body.errors as Record<string, string[]> | undefined;
    const detail = errors ? Object.values(errors).flat().join(' ') : body.detail;
    return new ApiError(response.status, body.title ?? response.statusText, detail ?? body.title ?? `Request failed (${response.status}).`, errors);
  } catch {
    return new ApiError(response.status, response.statusText, `Request failed (${response.status}).`);
  }
}

interface Options { method?: string; body?: unknown; form?: FormData; company?: string | null; signal?: AbortSignal }

export async function api<T>(path: string, options: Options = {}): Promise<T> {
  if (tokens && Date.now() > tokens.expiresAt) await refresh();
  const headers: Record<string, string> = {};
  if (tokens) headers.Authorization = `Bearer ${tokens.accessToken}`;
  const company = options.company === undefined ? session.company() : options.company;
  if (company) headers['X-Organization-Id'] = company;
  if (options.body !== undefined) headers['Content-Type'] = 'application/json';
  const response = await fetch(path, {
    method: options.method ?? (options.body !== undefined || options.form ? 'POST' : 'GET'),
    headers,
    body: options.form ?? (options.body !== undefined ? JSON.stringify(options.body) : undefined),
    signal: options.signal,
  });
  if (response.status === 401 && tokens) {
    await refresh();
    return api<T>(path, options);
  }
  if (!response.ok) throw await problem(response);
  if (response.status === 204 || response.headers.get('Content-Length') === '0') return undefined as T;
  const type = response.headers.get('Content-Type') ?? '';
  return (type.includes('json') ? await response.json() : undefined) as T;
}

/**
 * GraphQL spells enum values in upper snake case (PUBLISHED, NOT_STARTED) where the REST API says
 * Published and NotStarted: turn them back, so both APIs give the page the same values.
 */
const ENUM_FIELDS = new Set(['status', 'level', 'state', 'kind']);

function enums(value: unknown, key = ''): unknown {
  if (Array.isArray(value)) return value.map((item) => enums(item, key));
  if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([name, item]) => [name, enums(item, name)]));
  if (typeof value === 'string' && ENUM_FIELDS.has(key)) return value.toLowerCase().replace(/(^|_)([a-z])/g, (_, __, letter: string) => letter.toUpperCase());
  return value;
}

/** A GraphQL query against /graphql, in the current company. Errors come back as an ApiError. */
export async function graphql<T>(query: string, variables?: Record<string, unknown>): Promise<T> {
  const result = await api<{ data?: T; errors?: { message: string; extensions?: { code?: string } }[] }>('/graphql', { body: { query, variables } });
  if (result.errors?.length) throw new ApiError(400, 'GraphQL', result.errors.map((error) => error.message).join(' '));
  return enums(result.data) as T;
}
