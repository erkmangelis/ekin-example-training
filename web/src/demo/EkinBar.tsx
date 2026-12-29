import { useState } from 'react';
import { demoVisit, session } from '../lib/api';
import { navigate } from '../lib/router';
import { Dialog } from '../ui/Dialog';
import { Copy, External, Info, Refresh, Users } from '../ui/Icons';
import { useToast } from '../ui/Toast';
import './ekin.css';

// Everything in this file is about the demo, not about training. It is the only part of the page
// in Ekin's colours; the app itself has its own look.

const REPO = 'https://github.com/erkmangelis/ekin-example-training';
const COMMAND = 'ek new Training --auth identity --db postgres --architecture layered --email smtp --jobs hangfire --storage s3 --media --tenancy database --billing stripe --docstore marten --ai ollama --rag --graphql --agents claude';
const CONFIGURATOR = 'https://getekin.dev/new/?name=Training&auth=identity&db=postgres&architecture=layered&email=smtp&jobs=hangfire&storage=s3&media=true&tenancy=database&billing=stripe&docstore=marten&ai=ollama&rag=true&graphql=true&agents=claude';

const OPTIONS: [string, string][] = [
  ['--tenancy database', 'Every company gets a PostgreSQL database of its own, made when the company is. Accounts, companies and plans stay in the main database; courses, progress and files live in the company\'s.'],
  ['--docstore marten', 'A course is one JSON document (details, lessons, quiz questions) read and written whole, in the company\'s own database. Progress stays in EF Core tables.'],
  ['--media', 'Lesson videos are converted by FFmpeg in background jobs into HLS, MP4 and a poster, and played from storage through signed links.'],
  ['--ai ollama, --rag', 'Published lessons are cut into chunks and embedded into pgvector. The assistant answers from the company\'s own lessons only, names them, and counts each question against the plan.'],
  ['--graphql', 'The catalogue with your progress, and the team report, are GraphQL queries: one round trip each, fields picked by the page.'],
  ['--billing stripe', 'Plans limit people, courses, video storage and questions. Owners pay through Stripe Checkout, or a simulated provider when no Stripe keys are set, as here.'],
  ['--architecture layered', 'Course rules (grading, progress, what a course needs before it is published) are pure functions in the domain project, with unit tests; a test fails the build if a layer reaches outwards.'],
  ['--jobs hangfire, --email smtp', 'When a course becomes required, a job emails everyone in the company, once.'],
];

export function EkinBar() {
  const [hidden, setHidden] = useState(() => sessionStorage.getItem('training.bar') === 'hidden');
  const [panel, setPanel] = useState(false);
  const visit = demoVisit();

  const hide = (value: boolean) => {
    setHidden(value);
    sessionStorage.setItem('training.bar', value ? 'hidden' : 'shown');
  };

  if (!visit) return null;

  return (
    <>
      {hidden ? (
        <button type="button" className="ekin-pill" onClick={() => hide(false)} aria-label="Show the Ekin example bar">
          <img src="/ekin-mark.svg" alt="" width="18" height="18" /> Ekin example
        </button>
      ) : (
        <div className="ekin-bar" role="region" aria-label="About this example">
          <div className="ekin-bar-inner">
            <img src="/ekin-mark.svg" alt="" width="22" height="22" />
            <p className="ekin-bar-text">
              <strong>Example app made with Ekin.</strong>{' '}
              <span className="ekin-bar-sub">Two companies of your own, each in its own database. Close the tab and it starts fresh.</span>
            </p>
            <div className="ekin-bar-actions">
              {session.signedIn() && (
                <button type="button" className="ekin-btn" onClick={() => { session.signOut(); navigate('/', true); }}>
                  <Users /> <span>Switch person</span>
                </button>
              )}
              <button type="button" className="ekin-btn strong" onClick={() => setPanel(true)}>
                <Info /> <span>How it's built</span>
              </button>
              <button type="button" className="ekin-btn icon" onClick={() => hide(true)} aria-label="Hide this bar">×</button>
            </div>
          </div>
        </div>
      )}
      {panel && <About onClose={() => setPanel(false)} />}
    </>
  );
}

function About({ onClose }: { onClose: () => void }) {
  const toast = useToast();
  const visit = demoVisit();
  return (
    <Dialog title="How this app is built" onClose={onClose} drawer>
      <div className="stack ekin-about" style={{ '--gap': '22px' } as React.CSSProperties}>
        <p>
          Training for companies: owners and admins make courses of video, reading and quiz lessons and make some required with a due
          date; everyone takes them, asks the assistant about them, and the team report shows who is behind. Each company has a database
          of its own. It was generated with <strong>Ekin 1.5.0</strong>, then the courses, the assistant, the report, the plans, this
          web app and the demo were written on top.
        </p>

        <section className="stack">
          <h3>The command</h3>
          <div className="ekin-code">
            <code>{COMMAND}</code>
            <button type="button" className="btn ghost icon-btn" aria-label="Copy the command" onClick={() => navigator.clipboard.writeText(COMMAND).then(() => toast('Command copied'))}>
              <Copy />
            </button>
          </div>
        </section>

        <section className="stack">
          <h3>Why these options</h3>
          <dl className="ekin-options">
            {OPTIONS.map(([option, why]) => (
              <div key={option}>
                <dt><code>{option}</code></dt>
                <dd>{why}</dd>
              </div>
            ))}
          </dl>
        </section>

        <section className="stack">
          <h3>Try it yourself</h3>
          <div className="stack" style={{ '--gap': '8px' } as React.CSSProperties}>
            <a className="btn primary" href={CONFIGURATOR} target="_blank" rel="noopener noreferrer">Open this setup in the configurator <External /></a>
            <a className="btn" href={REPO} target="_blank" rel="noopener noreferrer">Source code <External /></a>
            <a className="btn" href={`${REPO}/blob/main/docs/findings.md`} target="_blank" rel="noopener noreferrer">What fit, and what didn't <External /></a>
          </div>
        </section>

        <section className="stack small muted">
          <h3>Demo only</h3>
          <p>
            Each tab gets both sample companies of its own, two new databases, with people whose accounts exist only for this visit. They are
            erased {visit ? `at ${new Date(visit.expiresAt).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}` : 'after two hours'} by
            Ekin's own data deletion. Payments go through a simulated provider, and sign-ups and new companies are off. None of this is part of the app itself.
          </p>
          <button type="button" className="btn small" onClick={() => { sessionStorage.clear(); location.assign('/'); }}>
            <Refresh /> Start again with fresh data
          </button>
        </section>
      </div>
    </Dialog>
  );
}
