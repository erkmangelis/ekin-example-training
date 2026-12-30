import { useEffect, useState, useSyncExternalStore } from 'react';
import { api, session, startDemoVisit } from './lib/api';
import { navigate, usePath } from './lib/router';
import type { DemoVisit, Me, Organization } from './lib/types';
import { AssistantPage } from './app/AssistantPage';
import { CheckoutPage } from './app/CheckoutPage';
import { Failed, Loading, message } from './app/common';
import { CoursePage } from './app/CoursePage';
import { LearnPage } from './app/LearnPage';
import { CourseEditor, ManagePage } from './app/ManagePage';
import { PlanPage } from './app/PlanPage';
import { Shell, type Context } from './app/Shell';
import { NoCompany, SignIn, StartPage } from './app/StartPage';
import { TeamPage } from './app/TeamPage';
import { EkinBar } from './demo/EkinBar';


export function App() {
  const signedIn = useSyncExternalStore(session.subscribe, session.signedIn);
  const [visit, setVisit] = useState<DemoVisit | null | undefined>(undefined);
  const [visitError, setVisitError] = useState('');

  useEffect(() => {
    startDemoVisit().then(setVisit, (error: unknown) => { setVisit(null); setVisitError(message(error)); });
  }, []);

  return (
    <>
      {visit && <EkinBar />}
      {visit === undefined ? <Loading /> : !signedIn ? (visit ? <StartPage visit={visit} /> : <SignIn error={visitError} />) : <SignedIn />}
    </>
  );
}

function SignedIn() {
  const path = usePath();
  const company = useSyncExternalStore(session.subscribe, session.company);
  const [state, setState] = useState<{ me: Me; organizations: Organization[] } | null>(null);
  const [error, setError] = useState('');
  const [tick, setTick] = useState(0);

  useEffect(() => {
    Promise.all([api<Me>('/v1/me', { company: null }), api<Organization[]>('/v1/organizations', { company: null })])
      .then(([me, organizations]) => setState({ me, organizations }), (failure: unknown) => setError(message(failure)));
  }, [tick]);

  if (error) return <div className="page"><Failed error={error} retry={() => { setError(''); setTick(tick + 1); }} /></div>;
  if (!state) return <Loading />;
  const companies = state.organizations.filter((organization) => !organization.personal);
  if (companies.length === 0) return <NoCompany onCreated={(id) => { session.setCompany(id); setTick(tick + 1); }} />;
  const current = companies.find((item) => item.id === company) ?? companies[0]!;
  if (current.id !== company) {
    session.setCompany(current.id);
    return <Loading />;
  }

  if (path === '/simulated-checkout') return <CheckoutPage />;

  const context: Context = { me: state.me, companies, company: current, editor: current.role !== 'member' };
  return (
    <Shell context={context} path={path}>
      <Route path={path} context={context} />
    </Shell>
  );
}

function Route({ path, context }: { path: string; context: Context }) {
  const company = context.company.id;
  const [, section, id] = path.split('/');
  switch (section) {
    case '':
      return <LearnPage key={company} context={context} />;
    case 'courses':
      return id ? <CoursePage key={`${company}/${id}`} id={id} company={company} /> : <LearnPage context={context} />;
    case 'assistant':
      return <AssistantPage key={company} context={context} />;
    case 'manage':
      if (!context.editor) return <Forbidden />;
      return id ? <CourseEditor key={`${company}/${id}`} id={id} company={company} /> : <ManagePage key={company} company={company} />;
    case 'team':
      return context.editor ? <TeamPage key={company} company={company} /> : <Forbidden />;
    case 'plan':
    case 'billing':
      return <PlanPage key={company} context={context} />;
    default:
      return <div className="empty">This page does not exist. <a href="/" onClick={(event) => { event.preventDefault(); navigate('/'); }}>Go to your training</a>.</div>;
  }
}

const Forbidden = () => <div className="empty">Only the company's owners and admins see this page.</div>;
