import { useEffect, useState, type ReactNode } from 'react';
import { api, demoVisit, session } from '../lib/api';
import { linkHandler, navigate } from '../lib/router';
import type { Me, Organization } from '../lib/types';
import { Cap, LogOut, Users } from '../ui/Icons';
import { initials } from './common';

export interface Context {
  me: Me;
  companies: Organization[];
  company: Organization;
  editor: boolean;
}

/** The top bar: the company you work in (each one its own database), the sections, and who you are. */
export function Shell({ context, path, children }: { context: Context; path: string; children: ReactNode }) {
  const { me, companies, company, editor } = context;
  const name = me.profile.displayName ?? me.email ?? 'You';
  const links: [string, string][] = [
    ['/', 'My training'],
    ['/assistant', 'Assistant'],
    ...(editor ? ([['/manage', 'Courses'], ['/team', 'Team progress']] as [string, string][]) : []),
    ['/plan', 'Plan'],
  ];
  const current = (to: string) => (to === '/' ? path === '/' || path.startsWith('/courses/') : path.startsWith(to));

  return (
    <>
      <header className="topbar">
        <div className="topbar-inner">
          <a className="brand" href="/" onClick={linkHandler('/')}>
            <span className="brand-mark"><Cap /></span>
            <span>Training</span>
          </a>
          <nav className="nav" aria-label="Sections">
            {links.map(([to, label]) => (
              <a key={to} href={to} onClick={linkHandler(to)} aria-current={current(to) ? 'page' : undefined}>{label}</a>
            ))}
          </nav>
          <select
            className="company-select"
            aria-label="Company"
            value={company.id}
            onChange={(event) => { session.setCompany(event.target.value); navigate('/'); }}
          >
            {companies.map((item) => <option key={item.id} value={item.id}>{item.name}</option>)}
          </select>
          <UserMenu name={name} role={company.role} />
        </div>
      </header>
      <main className="page">{children}</main>
    </>
  );
}

function UserMenu({ name, role }: { name: string; role: string }) {
  const [open, setOpen] = useState(false);
  useEffect(() => {
    if (!open) return;
    const close = () => setOpen(false);
    window.addEventListener('click', close);
    return () => window.removeEventListener('click', close);
  }, [open]);
  const demo = demoVisit() !== null;
  return (
    <div style={{ position: 'relative' }}>
      <button type="button" className="btn ghost" style={{ padding: '0 6px' }} aria-haspopup="menu" aria-expanded={open} onClick={(event) => { event.stopPropagation(); setOpen(!open); }}>
        <span className="avatar">{initials(name)}</span>
      </button>
      {open && (
        <div role="menu" className="panel" style={{ position: 'absolute', right: 0, top: 44, width: 240, padding: 12, gap: 8, zIndex: 30 }}>
          <div className="stack" style={{ '--gap': '2px', padding: '4px 6px 8px' } as React.CSSProperties}>
            <strong>{name}</strong>
            <span className="small muted">{role === 'owner' ? 'Owner' : role === 'admin' ? 'Admin' : 'Member'} of this company</span>
          </div>
          {demo && (
            <button type="button" role="menuitem" className="btn small" onClick={() => { session.signOut(); navigate('/', true); }}>
              <Users /> Be someone else
            </button>
          )}
          {!demo && (
            <button type="button" role="menuitem" className="btn small" onClick={async () => { await api('/v1/auth/logout', { method: 'POST', body: {} }).catch(() => {}); session.signOut(); navigate('/', true); }}>
              <LogOut /> Sign out
            </button>
          )}
        </div>
      )}
    </div>
  );
}
