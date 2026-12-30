import { useState } from 'react';
import { api, signIn } from '../lib/api';
import type { DemoVisit } from '../lib/types';
import { Cap } from '../ui/Icons';
import { initials, message } from './common';

const ROLE: Record<string, string> = { owner: 'Owner', admin: 'Admin', member: 'Member' };

/** The demo's door: the visit's sample people, each signing in with the visit's own password. */
export function StartPage({ visit }: { visit: DemoVisit }) {
  const [busy, setBusy] = useState('');
  const [error, setError] = useState('');
  const go = async (key: string, email: string, company: string) => {
    setBusy(key);
    setError('');
    try {
      sessionStorage.setItem('training.company', company);
      await signIn(email, visit.password);
    } catch (failure) {
      setError(message(failure));
      setBusy('');
    }
  };
  return (
    <div className="start">
      <div className="start-inner">
        <div className="stack" style={{ '--gap': '10px' } as React.CSSProperties}>
          <span className="brand-mark" style={{ width: 44, height: 44, borderRadius: 13 }}><Cap /></span>
          <h1 style={{ fontSize: '2rem' }}>Training for every team</h1>
          <p className="muted" style={{ maxWidth: 640, fontSize: '1.05rem' }}>
            Courses with video, reading and quizzes, required training with due dates, a team report and an assistant that answers from
            your own lessons. Two sample companies are ready for you, each in a database of its own. Pick who you want to be.
          </p>
        </div>
        {error && <div className="error-box">{error}</div>}
        <div className="people">
          {visit.people.map((person) => (
            <button key={person.key} type="button" className="person" disabled={busy !== ''} onClick={() => go(person.key, person.email, person.companies[0]!.id)}>
              <span className="avatar">{initials(person.name)}</span>
              <span className="stack" style={{ '--gap': '2px' } as React.CSSProperties}>
                <strong>{busy === person.key ? 'Signing in…' : person.name}</strong>
                {person.companies.map((company) => <span key={company.id} className="small muted">{ROLE[company.role]} at {company.name}</span>)}
              </span>
            </button>
          ))}
        </div>
        <p className="small faint">Owners and admins make courses and see the team report. Priya works at both companies: switch between them at the top.</p>
      </div>
    </div>
  );
}

export function SignIn({ error: startError }: { error?: string }) {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState(startError ?? '');
  return (
    <div className="start">
      <form className="signin" onSubmit={async (event) => {
        event.preventDefault();
        setBusy(true);
        setError('');
        try { await signIn(email, password); } catch (failure) { setError(message(failure) || 'Wrong email or password.'); setBusy(false); }
      }}>
        <span className="brand-mark"><Cap /></span>
        <h1>Sign in to Training</h1>
        {error && <div className="error-box">{error}</div>}
        <label className="field">Email<input type="email" autoComplete="username" value={email} onChange={(event) => setEmail(event.target.value)} required /></label>
        <label className="field">Password<input type="password" autoComplete="current-password" value={password} onChange={(event) => setPassword(event.target.value)} required /></label>
        <button type="submit" className="btn primary" disabled={busy}>{busy ? 'Signing in…' : 'Sign in'}</button>
      </form>
    </div>
  );
}

/** A signed-in account that belongs to no company yet makes one: it gets a database of its own. */
export function NoCompany({ onCreated }: { onCreated: (id: string) => void }) {
  const [name, setName] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  return (
    <div className="start">
      <form className="signin" onSubmit={async (event) => {
        event.preventDefault();
        setBusy(true);
        setError('');
        try {
          const company = await api<{ id: string }>('/v1/organizations', { body: { name }, company: null });
          onCreated(company.id);
        } catch (failure) {
          setError(message(failure));
          setBusy(false);
        }
      }}>
        <span className="brand-mark"><Cap /></span>
        <h1>Set up your company</h1>
        <p className="muted">You are not part of a company yet. Make one, or ask your company's admin for an invitation.</p>
        {error && <div className="error-box">{error}</div>}
        <label className="field">Company name<input type="text" value={name} minLength={2} maxLength={100} onChange={(event) => setName(event.target.value)} required /></label>
        <button type="submit" className="btn primary" disabled={busy}>{busy ? 'Creating…' : 'Create company'}</button>
      </form>
    </div>
  );
}
