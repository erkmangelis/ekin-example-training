import { useState } from 'react';
import { api } from '../lib/api';
import { linkHandler } from '../lib/router';
import type { AssistantAnswer } from '../lib/types';
import { Sparkle } from '../ui/Icons';
import { PageHead, message } from './common';
import type { Context } from './Shell';

const SUGGESTIONS: Record<string, string[]> = {
  'Larkspur Logistics': ['What do I do if I find a spill?', 'How heavy a load can I lift alone?', 'What makes an email look like phishing?'],
  'Juniper Dental Clinics': ['How long do sterilised pouches stay usable?', 'Who may see a patient\'s records?', 'What do I do if a record is sent to the wrong person?'],
};

/**
 * Questions about the company's own lessons. The answer comes only from published lessons the
 * retrieval index found for this company, and names them; each question counts against the plan.
 */
export function AssistantPage({ context }: { context: Context }) {
  const [question, setQuestion] = useState('');
  const [asked, setAsked] = useState('');
  const [answer, setAnswer] = useState<AssistantAnswer | null>(null);
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const ask = async (text: string) => {
    if (text.trim().length < 3) return;
    setBusy(true);
    setError('');
    setAnswer(null);
    setAsked(text);
    try {
      setAnswer(await api<AssistantAnswer>('/v1/assistant/questions', { body: { question: text } }));
    } catch (failure) {
      setError(message(failure));
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="stack" style={{ '--gap': '20px', maxWidth: 820 } as React.CSSProperties}>
      <PageHead title="Assistant" sub="Ask about anything in your company's courses. The answer comes from the published lessons alone, and says which ones." />
      <form className="ask" onSubmit={(event) => { event.preventDefault(); void ask(question); }}>
        <input type="text" value={question} maxLength={500} onChange={(event) => setQuestion(event.target.value)} placeholder="Ask a question about your training" aria-label="Your question" />
        <button type="submit" className="btn primary" disabled={busy || question.trim().length < 3}><Sparkle /> Ask</button>
      </form>
      {!answer && !busy && !error && (
        <div className="suggestions">
          {(SUGGESTIONS[context.company.name] ?? []).map((text) => (
            <button key={text} type="button" onClick={() => { setQuestion(text); void ask(text); }}>{text}</button>
          ))}
        </div>
      )}
      {busy && (
        <div className="answer"><div className="row"><div className="spinner" /><span className="muted">Reading the lessons for "{asked}"…</span></div></div>
      )}
      {error && <div className="error-box">{error}</div>}
      {answer && (
        <div className="answer">
          <span className="eyebrow">{asked}</span>
          <p className="answer-text">{answer.answer}</p>
          {answer.sources.length > 0 && (
            <div className="sources">
              <span className="small muted">From these lessons</span>
              {answer.sources.map((source) => {
                const to = `/courses/${source.courseId}`;
                return (
                  <a key={source.number} className="source" href={to} onClick={linkHandler(to)}>
                    <span className="n">{source.number}</span>
                    <span className="stack" style={{ '--gap': '2px' } as React.CSSProperties}>
                      <strong className="small">{source.title}</strong>
                      <span className="small muted">{excerpt(source.excerpt)}</span>
                    </span>
                  </a>
                );
              })}
            </div>
          )}
        </div>
      )}
    </div>
  );
}

/** Lesson text as plain words: no Markdown marks, and short. */
function excerpt(text: string) {
  const plain = text.replace(/(^|\s)(##|[-*]) /g, '$1').replace(/\*\*/g, '').replace(/\s+/g, ' ').trim();
  return plain.length > 240 ? `${plain.slice(0, 239).replace(/\s+\S*$/, '')}…` : plain;
}
