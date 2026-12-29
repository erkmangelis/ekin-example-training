import { useEffect, useRef, useState } from 'react';
import { api, ApiError } from '../lib/api';
import { bytes, date, minutes } from '../lib/format';
import { linkHandler, navigate } from '../lib/router';
import type { CourseCard, CourseDraft, LessonDraft, LessonKind, QuestionInput, VideoResponse } from '../lib/types';
import { ArrowLeft, Down, Plus, Trash, Up, Upload } from '../ui/Icons';
import { useToast } from '../ui/Toast';
import { Failed, KindIcon, Loading, PageHead, message, useLoad } from './common';

const COLORS = ['indigo', 'teal', 'amber', 'rose', 'sky', 'violet', 'emerald', 'slate'];

/** Every course of the company, drafts too, for owners and admins. */
export function ManagePage({ company }: { company: string }) {
  const { data, error, loading, reload } = useLoad((signal) => api<CourseCard[]>('/v1/courses', { signal }), [company]);
  const [creating, setCreating] = useState(false);
  const toast = useToast();

  const create = async () => {
    setCreating(true);
    try {
      const course = await api<CourseDraft>('/v1/courses', { body: { title: 'Untitled course', summary: '', category: '', level: 'Beginner', color: 'teal', lessons: [] } });
      navigate(`/manage/${course.id}`);
    } catch (failure) {
      toast(message(failure));
      setCreating(false);
    }
  };

  if (loading && !data) return <Loading />;
  if (error || !data) return <Failed error={error ?? ''} retry={reload} />;
  return (
    <>
      <PageHead title="Courses" sub="Make and change courses. Members see a course once it is published.">
        <button type="button" className="btn primary" onClick={create} disabled={creating}><Plus /> New course</button>
      </PageHead>
      <div className="table-wrap">
        <table>
          <thead><tr><th>Course</th><th>Status</th><th>Lessons</th><th>Required</th><th>Changed</th></tr></thead>
          <tbody>
            {data.map((course) => (
              <tr key={course.id}>
                <td className={`c-${course.color}`}>
                  <a href={`/manage/${course.id}`} onClick={linkHandler(`/manage/${course.id}`)} className="row" style={{ '--gap': '10px', textDecoration: 'none', color: 'inherit', flexWrap: 'nowrap' } as React.CSSProperties}>
                    <span style={{ width: 10, height: 34, borderRadius: 4, background: 'var(--c)', flex: 'none' }} />
                    <span className="stack" style={{ '--gap': '0' } as React.CSSProperties}><strong>{course.title}</strong><span className="tiny faint">{course.category || 'No category'}</span></span>
                  </a>
                </td>
                <td>{course.status === 'Published' ? <span className="badge done">Published</span> : <span className="badge draft">Draft</span>}</td>
                <td className="small">{course.lessonCount} · {minutes(course.minutes)}</td>
                <td className="small">{course.required ? `Yes, ${course.dueDays} days` : <span className="faint">No</span>}</td>
                <td className="small muted">{date(course.updatedAt)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  );
}

type EditLesson = Omit<LessonDraft, 'id'> & { id: string | null; key: string };

/** One course: its details, its lessons (videos upload and convert in the background), publishing and the requirement. */
export function CourseEditor({ id, company }: { id: string; company: string }) {
  const { data, error, loading, reload, setData } = useLoad((signal) => api<CourseDraft>(`/v1/courses/${id}/draft`, { signal }), [id, company]);
  const [form, setForm] = useState<CourseDraft | null>(null);
  const [lessons, setLessons] = useState<EditLesson[]>([]);
  const [dirty, setDirty] = useState(false);
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState('');
  const toast = useToast();

  useEffect(() => {
    if (!data) return;
    setForm(data);
    setLessons(data.lessons.map((lesson) => ({ ...lesson, key: lesson.id })));
    setDirty(false);
  }, [data]);

  if (loading && !data) return <Loading />;
  if (error || !data || !form) return <Failed error={error ?? ''} retry={reload} />;

  const change = (patch: Partial<CourseDraft>) => { setForm({ ...form, ...patch }); setDirty(true); };
  const changeLesson = (key: string, patch: Partial<EditLesson>) => { setLessons(lessons.map((lesson) => (lesson.key === key ? { ...lesson, ...patch } : lesson))); setDirty(true); };
  const add = (kind: LessonKind) => {
    setLessons([...lessons, {
      id: null, key: crypto.randomUUID(), kind, title: kind === 'Quiz' ? 'Check your knowledge' : '', minutes: kind === 'Quiz' ? 3 : 5, text: '',
      mediaId: null, videoStatus: null, passPercent: 70,
      questions: kind === 'Quiz' ? [{ prompt: '', options: ['', ''], answer: 0 }] : [],
    }]);
    setDirty(true);
  };
  const move = (index: number, by: number) => {
    const next = [...lessons];
    const [item] = next.splice(index, 1);
    next.splice(index + by, 0, item!);
    setLessons(next);
    setDirty(true);
  };

  const run = async (work: () => Promise<CourseDraft>, done?: string) => {
    setBusy(true);
    setProblem('');
    try {
      setData(await work());
      if (done) toast(done);
    } catch (failure) {
      setProblem(failure instanceof ApiError && failure.status === 409 ? 'Someone else changed this course since you opened it. Reload to see their version.' : message(failure));
    } finally {
      setBusy(false);
    }
  };
  const save = () => run(() => api<CourseDraft>(`/v1/courses/${id}`, {
    method: 'PUT',
    body: {
      title: form.title, summary: form.summary, category: form.category, level: form.level, color: form.color, version: form.version,
      lessons: lessons.map(({ id: lessonId, kind, title, minutes: length, text, mediaId, questions, passPercent }) => ({ id: lessonId, kind, title, minutes: length, text, mediaId, questions, passPercent })),
    },
  }), 'Saved');
  const publish = (on: boolean) => run(() => api<CourseDraft>(`/v1/courses/${id}/${on ? 'publish' : 'unpublish'}`, { body: {} }), on ? 'Published' : 'Back to draft');
  const require = (required: boolean, dueDays: number | null) => run(() => api<CourseDraft>(`/v1/courses/${id}/requirement`, { method: 'PUT', body: { required, dueDays } }), required ? 'Required for everyone' : 'No longer required');
  const remove = async () => {
    if (!confirm(`Delete "${form.title}" and everyone's progress in it?`)) return;
    setBusy(true);
    try {
      await api(`/v1/courses/${id}`, { method: 'DELETE' });
      navigate('/manage');
    } catch (failure) {
      setProblem(message(failure));
      setBusy(false);
    }
  };

  return (
    <div className={`c-${form.color}`}>
      <a href="/manage" onClick={linkHandler('/manage')} className="btn ghost small" style={{ marginBottom: 14, marginLeft: -10 }}><ArrowLeft /> Courses</a>
      <PageHead title={form.title || 'Untitled course'} sub={form.status === 'Published' ? 'Published: members can take it.' : 'Draft: only owners and admins see it.'}>
        <button type="button" className="btn primary" onClick={save} disabled={busy || !dirty}>{dirty ? 'Save changes' : 'Saved'}</button>
      </PageHead>
      {problem && <div className="error-box" style={{ marginBottom: 16 }}>{problem}</div>}
      <div className="editor">
        <div className="stack" style={{ '--gap': '16px' } as React.CSSProperties}>
          <div className="panel">
            <label className="field">Title<input type="text" value={form.title} maxLength={120} onChange={(event) => change({ title: event.target.value })} /></label>
            <label className="field">Summary<textarea style={{ minHeight: 70 }} value={form.summary} maxLength={600} onChange={(event) => change({ summary: event.target.value })} /></label>
            <div className="grid-2">
              <label className="field">Category<input type="text" value={form.category} maxLength={40} onChange={(event) => change({ category: event.target.value })} /></label>
              <label className="field">Level
                <select value={form.level} onChange={(event) => change({ level: event.target.value as CourseDraft['level'] })}>
                  <option>Beginner</option><option>Intermediate</option><option>Advanced</option>
                </select>
              </label>
            </div>
            <div className="field">Colour
              <div className="swatches">
                {COLORS.map((color) => <button key={color} type="button" className={`swatch c-${color}`} aria-label={color} aria-pressed={form.color === color} onClick={() => change({ color })} />)}
              </div>
            </div>
          </div>
          <h2 style={{ marginTop: 10 }}>Lessons</h2>
          {lessons.length === 0 && <div className="empty">No lessons yet. Add a video, a reading or a quiz.</div>}
          {lessons.map((lesson, index) => (
            <LessonEditor key={lesson.key} lesson={lesson} index={index} count={lessons.length} onChange={(patch) => changeLesson(lesson.key, patch)} onMove={(by) => move(index, by)} onRemove={() => { setLessons(lessons.filter((item) => item.key !== lesson.key)); setDirty(true); }} />
          ))}
          <div className="row">
            <button type="button" className="btn" onClick={() => add('Video')}><Plus /> Video</button>
            <button type="button" className="btn" onClick={() => add('Reading')}><Plus /> Reading</button>
            <button type="button" className="btn" onClick={() => add('Quiz')}><Plus /> Quiz</button>
          </div>
        </div>
        <aside className="stack" style={{ '--gap': '16px' } as React.CSSProperties}>
          <div className="panel">
            <h3>Publishing</h3>
            {form.status === 'Published' ? (
              <>
                <p className="small muted">Members see it. Changes you save reach them right away.</p>
                <button type="button" className="btn" onClick={() => publish(false)} disabled={busy}>Back to draft</button>
              </>
            ) : (
              <>
                {data.publishProblems.length > 0 ? <ul className="problems">{data.publishProblems.map((item) => <li key={item}>{item}</li>)}</ul> : <p className="small muted">Ready to publish.</p>}
                <button type="button" className="btn primary" onClick={() => publish(true)} disabled={busy || dirty || data.publishProblems.length > 0}>Publish</button>
                {dirty && <span className="tiny faint">Save your changes first.</span>}
              </>
            )}
          </div>
          <RequirementPanel draft={data} busy={busy} onChange={require} />
          <div className="panel">
            <h3>Delete</h3>
            <p className="small muted">The course and everyone's progress in it go for good.</p>
            <button type="button" className="btn danger" onClick={remove} disabled={busy}><Trash /> Delete course</button>
          </div>
        </aside>
      </div>
    </div>
  );
}

function RequirementPanel({ draft, busy, onChange }: { draft: CourseDraft; busy: boolean; onChange: (required: boolean, days: number | null) => void }) {
  const [days, setDays] = useState(draft.dueDays ?? 14);
  return (
    <div className="panel">
      <h3>Required training</h3>
      <p className="small muted">{draft.required
        ? `Everyone has ${draft.dueDays} days to finish it, counted from when it became required. Members got an email.`
        : 'Make it required for everyone in the company, with days to finish. Members get an email when it is published.'}</p>
      <label className="field">Days to finish<input type="number" min={1} max={365} value={days} onChange={(event) => setDays(Number(event.target.value))} /></label>
      <div className="row">
        <button type="button" className="btn" onClick={() => onChange(true, days)} disabled={busy || days < 1}>{draft.required ? 'Change days' : 'Make required'}</button>
        {draft.required && <button type="button" className="btn ghost" onClick={() => onChange(false, null)} disabled={busy}>Not required</button>}
      </div>
    </div>
  );
}

function LessonEditor({ lesson, index, count, onChange, onMove, onRemove }: {
  lesson: EditLesson; index: number; count: number;
  onChange: (patch: Partial<EditLesson>) => void; onMove: (by: number) => void; onRemove: () => void;
}) {
  const setQuestion = (at: number, patch: Partial<QuestionInput>) => onChange({ questions: lesson.questions.map((question, i) => (i === at ? { ...question, ...patch } : question)) });
  return (
    <div className="lesson-edit">
      <header>
        <span style={{ color: 'var(--c)' }}><KindIcon kind={lesson.kind} /></span>
        <strong className="grow">{index + 1}. {lesson.kind}</strong>
        <button type="button" className="btn ghost icon-btn small" aria-label="Move up" disabled={index === 0} onClick={() => onMove(-1)}><Up /></button>
        <button type="button" className="btn ghost icon-btn small" aria-label="Move down" disabled={index === count - 1} onClick={() => onMove(1)}><Down /></button>
        <button type="button" className="btn ghost icon-btn small" aria-label="Remove lesson" onClick={onRemove}><Trash /></button>
      </header>
      <div className="grid-2" style={{ gridTemplateColumns: '1fr 110px' }}>
        <label className="field">Title<input type="text" value={lesson.title} maxLength={120} onChange={(event) => onChange({ title: event.target.value })} /></label>
        <label className="field">Minutes<input type="number" min={1} max={240} value={lesson.minutes} onChange={(event) => onChange({ minutes: Number(event.target.value) })} /></label>
      </div>
      {lesson.kind === 'Video' && <VideoField lesson={lesson} onChange={onChange} />}
      {lesson.kind !== 'Quiz' && (
        <label className="field">{lesson.kind === 'Video' ? 'Notes under the video' : 'Text'} <span className="hint">## for a heading, - for a list</span>
          <textarea value={lesson.text} style={{ minHeight: lesson.kind === 'Video' ? 70 : 160 }} onChange={(event) => onChange({ text: event.target.value })} />
        </label>
      )}
      {lesson.kind === 'Quiz' && (
        <>
          <label className="field" style={{ maxWidth: 180 }}>Pass mark (%)<input type="number" min={1} max={100} value={lesson.passPercent} onChange={(event) => onChange({ passPercent: Number(event.target.value) })} /></label>
          {lesson.questions.map((question, at) => (
            <div key={at} className="question">
              <div className="row"><strong className="grow small">Question {at + 1}</strong><button type="button" className="btn ghost small" onClick={() => onChange({ questions: lesson.questions.filter((_, i) => i !== at) })}>Remove</button></div>
              <input type="text" placeholder="The question" value={question.prompt} onChange={(event) => setQuestion(at, { prompt: event.target.value })} />
              {question.options.map((option, choice) => (
                <div key={choice} className="row" style={{ flexWrap: 'nowrap' }}>
                  <input type="radio" name={`${lesson.key}-${at}`} checked={question.answer === choice} onChange={() => setQuestion(at, { answer: choice })} aria-label={`Option ${choice + 1} is the right answer`} />
                  <input type="text" placeholder={`Option ${choice + 1}`} value={option} onChange={(event) => setQuestion(at, { options: question.options.map((value, i) => (i === choice ? event.target.value : value)) })} />
                  {question.options.length > 2 && <button type="button" className="btn ghost icon-btn small" aria-label="Remove option" onClick={() => setQuestion(at, { options: question.options.filter((_, i) => i !== choice), answer: question.answer >= choice && question.answer > 0 ? question.answer - 1 : question.answer })}><Trash /></button>}
                </div>
              ))}
              <div className="row">
                {question.options.length < 6 && <button type="button" className="btn small" onClick={() => setQuestion(at, { options: [...question.options, ''] })}><Plus /> Option</button>}
                <span className="tiny faint">The selected option is the right answer.</span>
              </div>
            </div>
          ))}
          <button type="button" className="btn small" style={{ justifySelf: 'start' }} onClick={() => onChange({ questions: [...lesson.questions, { prompt: '', options: ['', ''], answer: 0 }] })}><Plus /> Question</button>
        </>
      )}
    </div>
  );
}

/** Uploads a video; Ekin's media pipeline converts it with FFmpeg in a job while the page polls its status. */
function VideoField({ lesson, onChange }: { lesson: EditLesson; onChange: (patch: Partial<EditLesson>) => void }) {
  const [video, setVideo] = useState<VideoResponse | null>(null);
  const [error, setError] = useState('');
  const [uploading, setUploading] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  const mediaId = lesson.mediaId;
  const status = video?.status ?? lesson.videoStatus;

  useEffect(() => {
    if (!mediaId || status === 'ready' || status === 'failed') return;
    const timer = window.setInterval(() => {
      api<VideoResponse>(`/v1/courses/videos/${mediaId}`).then((value) => { setVideo(value); if (value.status === 'ready' || value.status === 'failed') onChange({ videoStatus: value.status }); }).catch(() => {});
    }, 2000);
    return () => window.clearInterval(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [mediaId, status]);

  const upload = async (file: File) => {
    setUploading(true);
    setError('');
    const form = new FormData();
    form.append('file', file);
    try {
      const added = await api<VideoResponse>('/v1/courses/videos', { form });
      setVideo(added);
      onChange({ mediaId: added.mediaId, videoStatus: added.status });
    } catch (failure) {
      setError(message(failure));
    } finally {
      setUploading(false);
    }
  };

  return (
    <div className="note-box row spread">
      <span>
        {uploading ? 'Uploading…'
          : !mediaId ? 'No video yet. MP4, MOV, WebM or MKV.'
          : status === 'ready' ? `Video ready${video ? ` (${video.fileName}, ${bytes(video.size)})` : ''}.`
          : status === 'failed' ? `The video could not be converted${video?.error ? `: ${video.error}` : '.'}`
          : `Converting the video${video ? `: ${video.progress}%` : '…'}`}
        {error && <span style={{ color: 'var(--danger)', display: 'block' }}>{error}</span>}
      </span>
      <input ref={input} type="file" accept="video/*" hidden onChange={(event) => { const file = event.target.files?.[0]; if (file) void upload(file); event.target.value = ''; }} />
      <button type="button" className="btn small" onClick={() => input.current?.click()} disabled={uploading}><Upload /> {mediaId ? 'Replace' : 'Upload video'}</button>
    </div>
  );
}
