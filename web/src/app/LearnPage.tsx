import { graphql } from '../lib/api';
import { minutes } from '../lib/format';
import { linkHandler } from '../lib/router';
import type { CatalogueCourse } from '../lib/types';
import { BookOpen } from '../ui/Icons';
import { Failed, Loading, PageHead, ProgressBadge, useLoad } from './common';
import type { Context } from './Shell';

// One GraphQL query brings every published course with the caller's own progress, which is what
// this page needs and no more.
const QUERY = `{
  courses {
    course { id title summary category level color status required dueAt lessonCount minutes }
    myProgress { percent state lessonsDone lessonCount overdue dueAt completedAt }
  }
}`;

export function LearnPage({ context }: { context: Context }) {
  const { data, error, loading, reload } = useLoad(() => graphql<{ courses: CatalogueCourse[] }>(QUERY).then((result) => result.courses), [context.company.id]);
  const name = context.me.profile.displayName?.split(' ')[0];

  if (loading && !data) return <Loading />;
  if (error) return <Failed error={error} retry={reload} />;
  const published = (data ?? []).filter((item) => item.course.status === 'Published');
  const required = published.filter((item) => item.course.required && item.myProgress.state !== 'Completed')
    .sort((a, b) => (a.myProgress.dueAt ?? '').localeCompare(b.myProgress.dueAt ?? ''));
  const going = published.filter((item) => !item.course.required && item.myProgress.state === 'InProgress');
  const rest = published.filter((item) => !required.includes(item) && !going.includes(item) && item.myProgress.state !== 'Completed');
  const done = published.filter((item) => item.myProgress.state === 'Completed');
  const overdue = required.filter((item) => item.myProgress.overdue).length;

  return (
    <>
      <PageHead
        title={name ? `Hello, ${name}` : 'My training'}
        sub={required.length === 0
          ? 'Nothing required of you right now.'
          : `${required.length} required ${required.length === 1 ? 'course' : 'courses'} to finish${overdue ? `, ${overdue} overdue` : ''}.`}
      />
      {published.length === 0 && <div className="empty">{context.editor ? 'No published courses yet. Make one under Courses.' : 'No courses yet. Your company has not published any.'}</div>}
      <Group title="Required for you" items={required} />
      <Group title="Carry on" items={going} />
      <Group title="Catalogue" items={rest} />
      <Group title="Completed" items={done} />
    </>
  );
}

function Group({ title, items }: { title: string; items: CatalogueCourse[] }) {
  if (items.length === 0) return null;
  return (
    <section className="section">
      <h2>{title} <span className="count">{items.length}</span></h2>
      <div className="cards">{items.map((item) => <CourseTile key={item.course.id} item={item} />)}</div>
    </section>
  );
}

function CourseTile({ item }: { item: CatalogueCourse }) {
  const { course, myProgress } = item;
  const to = `/courses/${course.id}`;
  return (
    <a className={`card c-${course.color}`} href={to} onClick={linkHandler(to)}>
      <div className="cover">
        <span className="glyph"><BookOpen /></span>
        <ProgressBadge progress={myProgress} required={course.required} />
      </div>
      <div className="card-body">
        <span className="eyebrow">{course.category || 'General'}</span>
        <h3>{course.title}</h3>
        <p className="small muted">{course.summary}</p>
      </div>
      <div className="card-foot">
        <div className="card-meta">
          <span>{course.lessonCount} lessons</span>
          <span>{minutes(course.minutes)}</span>
          <span>{course.level}</span>
          {myProgress.state !== 'NotStarted' && <span>{myProgress.percent}% done</span>}
        </div>
        <div className="bar" aria-hidden="true"><span style={{ width: `${myProgress.percent}%` }} /></div>
      </div>
    </a>
  );
}
