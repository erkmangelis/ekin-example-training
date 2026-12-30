import { useState } from 'react';
import { api } from '../lib/api';
import { navigate } from '../lib/router';
import { Card } from '../ui/Icons';
import { message } from './common';

/**
 * The simulated provider's checkout: what Stripe's page would be, without a card. Paying applies
 * the subscription on the server the same way Stripe's webhook would.
 */
export function CheckoutPage() {
  const query = new URLSearchParams(location.search);
  const session = query.get('session') ?? '';
  const plan = query.get('plan') ?? '';
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  const pay = async () => {
    setBusy(true);
    setError('');
    try {
      await api(`/v1/billing/simulated/${encodeURIComponent(session)}/pay`, { method: 'POST', company: null });
      navigate('/plan', true);
    } catch (failure) {
      setError(message(failure));
      setBusy(false);
    }
  };

  return (
    <div className="start">
      <div className="signin checkout">
        <span className="brand-mark"><Card /></span>
        <h1>Simulated checkout</h1>
        <p className="muted">
          This app runs without Stripe keys, so payments go through a simulated provider. Nothing is charged. With keys set, this step
          is Stripe's own checkout page.
        </p>
        <div className="note-box">Plan: <strong>{plan || 'unknown'}</strong></div>
        {error && <div className="error-box">{error}</div>}
        <div className="row">
          <button type="button" className="btn primary" onClick={pay} disabled={busy || !session}>{busy ? 'Paying…' : 'Pay (simulated)'}</button>
          <button type="button" className="btn" onClick={() => navigate('/plan', true)}>Cancel</button>
        </div>
      </div>
    </div>
  );
}
