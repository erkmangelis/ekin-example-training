import { useState } from 'react';
import { api } from '../lib/api';
import { date, money, METERS } from '../lib/format';

function limitText(meter: string, limit: number | undefined) {
  const n = (value: number) => value.toLocaleString('en-US');
  switch (meter) {
    case 'members': return limit === undefined ? 'Any number of people' : `Up to ${n(limit)} people`;
    case 'courses': return limit === undefined ? 'Unlimited courses' : `Up to ${n(limit)} courses`;
    case 'video-mb': return limit === undefined ? 'Unlimited video' : limit >= 1024 ? `${n(Math.round(limit / 1024))} GB of video` : `${n(limit)} MB of video`;
    default: return limit === undefined ? 'Unlimited assistant questions' : `${n(limit)} assistant questions a month`;
  }
}
import { navigate } from '../lib/router';
import type { Billing, Plan } from '../lib/types';
import { Check } from '../ui/Icons';
import { useToast } from '../ui/Toast';
import { Failed, Loading, PageHead, message, useLoad } from './common';
import type { Context } from './Shell';

export function PlanPage({ context }: { context: Context }) {
  const id = context.company.id;
  const billing = useLoad((signal) => api<Billing>(`/v1/organizations/${id}/billing`, { signal }), [id]);
  const plans = useLoad((signal) => api<Plan[]>('/v1/billing/plans', { signal, company: null }), []);
  const [busy, setBusy] = useState('');
  const toast = useToast();
  const owner = context.company.role === 'owner';

  if ((billing.loading && !billing.data) || (plans.loading && !plans.data)) return <Loading />;
  if (billing.error || !billing.data) return <Failed error={billing.error ?? ''} retry={billing.reload} />;
  const current = billing.data;

  const checkout = async (plan: string) => {
    setBusy(plan);
    try {
      const { url } = await api<{ url: string }>(`/v1/organizations/${id}/billing/checkout`, { body: { planId: plan } });
      if (url.startsWith('/')) navigate(url);
      else location.assign(url);
    } catch (error) {
      toast(message(error));
      setBusy('');
    }
  };

  return (
    <>
      <PageHead
        title="Plan"
        sub={<>{context.company.name} is on <strong>{current.plan.name}</strong>{current.provider ? ` (paid through ${current.provider === 'simulated' ? 'the simulated provider' : 'Stripe'})` : ''}{current.currentPeriodEnd ? `, renews ${date(current.currentPeriodEnd)}` : ''}.</>}
      />
      <div className="stats">
        {current.usage.map((usage) => {
          const percent = usage.limit ? Math.min(100, Math.round((usage.used / usage.limit) * 100)) : 0;
          return (
            <div key={usage.meter} className="stat meter">
              <span className="small muted">{METERS[usage.meter] ?? usage.meter}</span>
              <strong style={{ fontSize: '1.3rem' }}>{usage.used.toLocaleString('en-US')}<span className="small faint"> / {usage.limit === null ? 'no limit' : usage.limit.toLocaleString('en-US')}</span></strong>
              {usage.limit !== null && <div className="bar"><span style={{ width: `${percent}%`, background: percent >= 90 ? 'var(--danger)' : undefined }} /></div>}
            </div>
          );
        })}
      </div>
      <section className="section">
        <h2>Plans</h2>
        <div className="plans">
          {[...(plans.data ?? [])].sort((a, b) => (a.monthlyPrice ?? 0) - (b.monthlyPrice ?? 0)).map((plan) => (
            <div key={plan.id} className={`plan${plan.id === current.plan.id ? ' current' : ''}`}>
              <div className="row spread"><h3>{plan.name}</h3>{plan.id === current.plan.id && <span className="badge required">Current</span>}</div>
              <div><span className="price">{money(plan.monthlyPrice, plan.currency)}</span>{plan.monthlyPrice !== null && <span className="muted"> / month</span>}</div>
              <ul>
                {['members', 'courses', 'video-mb', 'questions'].map((meter) => <li key={meter}><Check /> {limitText(meter, plan.limits[meter])}</li>)}
                {plan.features.includes('ai') && <li><Check /> The training assistant</li>}
              </ul>
              {plan.purchasable && plan.id !== current.plan.id && (
                <button type="button" className="btn primary" disabled={!owner || busy !== ''} onClick={() => checkout(plan.id)} title={owner ? undefined : 'Only owners pay'}>
                  {busy === plan.id ? 'Opening checkout…' : `Move to ${plan.name}`}
                </button>
              )}
            </div>
          ))}
        </div>
        {!owner && <p className="small faint" style={{ marginTop: 12 }}>Only the company's owners change the plan.</p>}
      </section>
    </>
  );
}
