import { graphql } from '../lib/api';
import { date } from '../lib/format';
import type { ProgressReport } from '../lib/types';
import { Failed, Loading, PageHead, initials, useLoad } from './common';

// The report is a GraphQL query: owners and admins pick the fields they need in one round trip.
const QUERY = `{
  report {
    completionPercent
    courses { id title required color }
    people { userId name email role completed overdue courses { courseId percent state overdue completedAt dueAt } }
  }
}`;

export function TeamPage({ company }: { company: string }) {
  const { data, error, loading, reload } = useLoad(() => graphql<{ report: ProgressReport }>(QUERY).then((result) => result.report), [company]);
  if (loading && !data) return <Loading />;
  if (error || !data) return <Failed error={error ?? ''} retry={reload} />;

  const courses = data.courses.filter((course) => course.required).concat(data.courses.filter((course) => !course.required));
  const overdue = data.people.reduce((sum, person) => sum + person.overdue, 0);
  const behind = data.people.filter((person) => person.overdue > 0).length;

  return (
    <>
      <PageHead title="Team progress" sub="Everyone's progress in the published courses, required ones first." />
      <div className="stats">
        <div className="stat"><span className="small muted">Required training done</span><strong>{data.completionPercent}%</strong></div>
        <div className="stat"><span className="small muted">People</span><strong>{data.people.length}</strong></div>
        <div className="stat"><span className="small muted">Overdue courses</span><strong style={{ color: overdue ? 'var(--danger)' : undefined }}>{overdue}</strong></div>
        <div className="stat"><span className="small muted">People behind</span><strong>{behind}</strong></div>
      </div>
      <section className="section">
        <div className="table-wrap">
          <table>
            <thead>
              <tr>
                <th>Person</th>
                {courses.map((course) => <th key={course.id} style={{ textAlign: 'center' }} title={course.title}>{course.title.length > 22 ? `${course.title.slice(0, 21)}…` : course.title}{course.required ? ' *' : ''}</th>)}
              </tr>
            </thead>
            <tbody>
              {data.people.map((person) => (
                <tr key={person.userId}>
                  <td>
                    <div className="row" style={{ '--gap': '10px', flexWrap: 'nowrap' } as React.CSSProperties}>
                      <span className="avatar">{initials(person.name)}</span>
                      <span className="stack" style={{ '--gap': '0' } as React.CSSProperties}>
                        <strong className="small">{person.name}</strong>
                        <span className="tiny faint">{person.role}</span>
                      </span>
                    </div>
                  </td>
                  {courses.map((course) => {
                    const cell = person.courses.find((item) => item.courseId === course.id);
                    if (!cell) return <td key={course.id} className="cell"><span className="pill">–</span></td>;
                    const kind = cell.state === 'Completed' ? 'done' : cell.overdue ? 'overdue' : cell.state === 'InProgress' ? 'progress' : '';
                    const label = cell.state === 'Completed' ? 'Done' : cell.overdue ? 'Overdue' : `${cell.percent}%`;
                    const title = cell.state === 'Completed' ? `Completed ${date(cell.completedAt)}` : cell.dueAt ? `Due ${date(cell.dueAt)}` : undefined;
                    return <td key={course.id} className="cell"><span className={`pill ${kind}`} title={title}>{label}</span></td>;
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <p className="small faint" style={{ marginTop: 10 }}>* Required for everyone.</p>
      </section>
    </>
  );
}
