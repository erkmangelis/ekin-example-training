import { useEffect, useRef, useState } from 'react';
import { api } from '../lib/api';
import { date, minutes } from '../lib/format';
import { linkHandler } from '../lib/router';
import type { LearnerCourse, LearnerLesson, LessonProgressResponse, QuizResult } from '../lib/types';
import { ArrowLeft, Check } from '../ui/Icons';
import { useToast } from '../ui/Toast';
import { Failed, KindIcon, Loading, ProgressBadge, Prose, message, useLoad } from './common';

export function CoursePage({ id, company }: { id: string; company: string }) {
  const { data: course, error, loading, reload, setData } = useLoad((signal) => api<LearnerCourse>(`/v1/courses/${id}`, { signal }), [id, company]);
  const [current, setCurrent] = useState<string | null>(null);

  useEffect(() => {
    if (course && !current) setCurrent((course.lessons.find((lesson) => !lesson.done) ?? course.lessons[0])?.id ?? null);
  }, [course, current]);

  if (loading && !course) return <Loading />;
  if (error || !course) return <Failed error={error ?? 'Not found.'} retry={reload} />;
  const lesson = course.lessons.find((item) => item.id === current) ?? course.lessons[0];

  const update = (result: LessonProgressResponse, extra: Partial<LearnerLesson> = {}) => setData({
    ...course,
    progress: result.course,
    lessons: course.lessons.map((item) => item.id === result.lessonId
      ? { ...item, done: result.done, watchedPercent: result.watchedPercent, bestScore: result.bestScore, ...extra }
      : item),
  });
  const next = () => {
    const index = course.lessons.findIndex((item) => item.id === lesson?.id);
    const following = course.lessons[index + 1];
    if (following) setCurrent(following.id);
  };

  return (
    <div className={`c-${course.color}`}>
      <a href="/" onClick={linkHandler('/')} className="btn ghost small" style={{ marginBottom: 14, marginLeft: -10 }}><ArrowLeft /> My training</a>
      <div className="page-head">
        <div className="stack" style={{ '--gap': '6px' } as React.CSSProperties}>
          <span className="eyebrow">{course.category || 'Course'} · {course.level}</span>
          <h1>{course.title}</h1>
          <p className="muted" style={{ maxWidth: 680 }}>{course.summary}</p>
        </div>
        <div className="stack" style={{ '--gap': '8px', minWidth: 220 } as React.CSSProperties}>
          <div className="row spread small"><ProgressBadge progress={course.progress} required={course.required} /><span className="muted">{course.progress.lessonsDone} of {course.progress.lessonCount} lessons</span></div>
          <div className="bar"><span style={{ width: `${course.progress.percent}%` }} /></div>
          {course.progress.completedAt && <span className="small muted">Completed {date(course.progress.completedAt)}</span>}
        </div>
      </div>
      <div className="player">
        <nav className="lesson-list" aria-label="Lessons">
          <ol>
            {course.lessons.map((item, index) => (
              <li key={item.id}>
                <button type="button" aria-current={item.id === lesson?.id} onClick={() => setCurrent(item.id)}>
                  <span className={`lesson-dot${item.done ? ' done' : ''}`}>{item.done ? <Check /> : index + 1}</span>
                  <span className="stack" style={{ '--gap': '1px' } as React.CSSProperties}>
                    <span className="small strong">{item.title}</span>
                    <span className="tiny faint">{item.kind} · {minutes(item.minutes)}{item.bestScore !== null ? ` · best ${item.bestScore}%` : ''}</span>
                  </span>
                </button>
              </li>
            ))}
          </ol>
        </nav>
        {lesson && (
          <article className="lesson-pane stack" style={{ '--gap': '18px' } as React.CSSProperties} key={lesson.id}>
            <div className="row" style={{ '--gap': '10px' } as React.CSSProperties}>
              <span style={{ color: 'var(--c)' }}><KindIcon kind={lesson.kind} /></span>
              <h2 style={{ fontSize: '1.3rem' }}>{lesson.title}</h2>
              {lesson.done && <span className="badge done"><Check /> Done</span>}
            </div>
            {lesson.kind === 'Video' && <VideoLesson course={course.id} lesson={lesson} onProgress={update} />}
            {lesson.kind === 'Reading' && <ReadingLesson course={course.id} lesson={lesson} onDone={(result) => { update(result); next(); }} />}
            {lesson.kind === 'Quiz' && <QuizLesson course={course.id} lesson={lesson} onResult={(result) => update(result.progress)} />}
          </article>
        )}
      </div>
    </div>
  );
}

/** Plays the MP4 rendition; the server counts a video as watched at 90%. Progress is sent in steps, not every second. */
function VideoLesson({ course, lesson, onProgress }: { course: string; lesson: LearnerLesson; onProgress: (result: LessonProgressResponse) => void }) {
  const sent = useRef(lesson.watchedPercent);
  if (!lesson.video?.mp4) return <div className="note-box">The video is still being prepared. Come back in a minute.</div>;
  const report = (percent: number) => {
    if (percent < sent.current + 10 && percent < 100) return;
    sent.current = percent;
    api<LessonProgressResponse>(`/v1/courses/${course}/lessons/${lesson.id}/watch`, { body: { percent } }).then(onProgress).catch(() => {});
  };
  return (
    <>
      <video
        className="video"
        controls
        preload="metadata"
        src={lesson.video.mp4}
        poster={lesson.video.poster ?? undefined}
        onTimeUpdate={(event) => {
          const video = event.currentTarget;
          if (video.duration) report(Math.min(100, Math.round((video.currentTime / video.duration) * 100)));
        }}
        onEnded={() => report(100)}
      />
      {lesson.text && <p className="muted">{lesson.text}</p>}
      <p className="small faint">{lesson.done ? 'Watched.' : `Watched ${lesson.watchedPercent}%. It counts as done at 90%.`}</p>
    </>
  );
}

function ReadingLesson({ course, lesson, onDone }: { course: string; lesson: LearnerLesson; onDone: (result: LessonProgressResponse) => void }) {
  const [busy, setBusy] = useState(false);
  const toast = useToast();
  return (
    <>
      <Prose text={lesson.text} />
      <div className="row">
        <button
          type="button"
          className="btn primary"
          disabled={busy}
          onClick={async () => {
            setBusy(true);
            try { onDone(await api(`/v1/courses/${course}/lessons/${lesson.id}/complete`, { body: {} })); }
            catch (error) { toast(message(error)); }
            finally { setBusy(false); }
          }}
        >
          <Check /> {lesson.done ? 'Read, next lesson' : 'Mark as read'}
        </button>
      </div>
    </>
  );
}

/** The answers are graded on the server: the page never has them. */
function QuizLesson({ course, lesson, onResult }: { course: string; lesson: LearnerLesson; onResult: (result: QuizResult) => void }) {
  const [answers, setAnswers] = useState<(number | undefined)[]>(() => lesson.questions.map(() => undefined));
  const [result, setResult] = useState<QuizResult | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const complete = answers.every((answer) => answer !== undefined);

  const submit = async () => {
    setBusy(true);
    setError('');
    try {
      const graded = await api<QuizResult>(`/v1/courses/${course}/lessons/${lesson.id}/quiz`, { body: { answers } });
      setResult(graded);
      onResult(graded);
      window.scrollTo({ top: 0, behavior: 'smooth' });
    } catch (failure) {
      setError(message(failure));
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <p className="muted">{lesson.questions.length} questions. You pass with {lesson.passPercent}% or more{lesson.bestScore !== null ? `; your best so far is ${lesson.bestScore}%` : ''}.</p>
      {result && (
        <div className={`score ${result.passed ? 'pass' : 'fail'}`} role="status">
          <strong>{result.score}%</strong>
          <span>{result.passed ? 'Passed. Well done.' : `Not quite: you need ${result.passPercent}%. Look at the marked questions and try again.`}</span>
        </div>
      )}
      {lesson.questions.map((question, index) => (
        <fieldset key={question.id} className={`question${result ? (result.correct[index] ? ' right' : ' wrong') : ''}`} style={{ margin: 0 }}>
          <legend className="sr-only">Question {index + 1}</legend>
          <strong>{index + 1}. {question.prompt}</strong>
          {question.options.map((option, choice) => (
            <label key={choice} className="option">
              <input
                type="radio"
                name={question.id}
                checked={answers[index] === choice}
                onChange={() => { setAnswers(answers.map((value, i) => (i === index ? choice : value))); setResult(null); }}
              />
              <span>{option}</span>
            </label>
          ))}
        </fieldset>
      ))}
      {error && <div className="error-box">{error}</div>}
      <div className="row">
        <button type="button" className="btn primary" disabled={!complete || busy} onClick={submit}>{result ? 'Submit again' : 'Submit answers'}</button>
        {!complete && <span className="small faint">Answer every question to submit.</span>}
      </div>
    </>
  );
}
