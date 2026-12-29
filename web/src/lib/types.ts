// The API's shapes, as the web app reads them. Names follow the JSON (camelCase).

export type CourseStatus = 'Draft' | 'Published';
export type CourseLevel = 'Beginner' | 'Intermediate' | 'Advanced';
export type LessonKind = 'Video' | 'Reading' | 'Quiz';
export type CourseState = 'NotStarted' | 'InProgress' | 'Completed';

export interface CourseCard {
  id: string;
  title: string;
  summary: string;
  category: string;
  level: CourseLevel;
  color: string;
  status: CourseStatus;
  required: boolean;
  dueDays: number | null;
  dueAt: string | null;
  lessonCount: number;
  minutes: number;
  updatedAt: string;
}

export interface CourseProgress {
  lessonsDone: number;
  lessonCount: number;
  percent: number;
  state: CourseState;
  completedAt: string | null;
  dueAt: string | null;
  overdue: boolean;
}

export interface CatalogueCourse {
  course: CourseCard;
  myProgress: CourseProgress;
}

export interface VideoLinks {
  hls: string | null;
  mp4: string | null;
  poster: string | null;
  durationSeconds: number | null;
  expiresAt: string;
}

export interface LearnerLesson {
  id: string;
  kind: LessonKind;
  title: string;
  minutes: number;
  text: string;
  video: VideoLinks | null;
  questions: { id: string; prompt: string; options: string[] }[];
  passPercent: number;
  done: boolean;
  watchedPercent: number;
  bestScore: number | null;
}

export interface LearnerCourse {
  id: string;
  title: string;
  summary: string;
  category: string;
  level: CourseLevel;
  color: string;
  required: boolean;
  dueAt: string | null;
  progress: CourseProgress;
  lessons: LearnerLesson[];
}

export interface LessonProgressResponse {
  lessonId: string;
  done: boolean;
  watchedPercent: number;
  bestScore: number | null;
  course: CourseProgress;
}

export interface QuizResult {
  score: number;
  passed: boolean;
  passPercent: number;
  correct: boolean[];
  progress: LessonProgressResponse;
}

export interface QuestionInput {
  id?: string | null;
  prompt: string;
  options: string[];
  answer: number;
}

export interface LessonDraft {
  id: string;
  kind: LessonKind;
  title: string;
  minutes: number;
  text: string;
  mediaId: string | null;
  videoStatus: string | null;
  questions: QuestionInput[];
  passPercent: number;
}

export interface CourseDraft {
  id: string;
  title: string;
  summary: string;
  category: string;
  level: CourseLevel;
  color: string;
  status: CourseStatus;
  required: boolean;
  dueDays: number | null;
  lessons: LessonDraft[];
  publishProblems: string[];
  updatedAt: string;
  version: string;
}

export interface VideoResponse {
  mediaId: string;
  fileName: string;
  size: number;
  status: string;
  progress: number;
  error: string | null;
  durationSeconds: number | null;
}

export interface AssistantAnswer {
  answer: string;
  found: boolean;
  sources: { number: number; courseId: string; lessonId: string; title: string; excerpt: string }[];
}

export interface Organization {
  id: string;
  name: string;
  role: 'owner' | 'admin' | 'member';
  personal: boolean;
}

export interface Me {
  id: string;
  email: string | null;
  profile: { displayName: string | null };
}

export interface Plan {
  id: string;
  name: string;
  features: string[];
  limits: Record<string, number>;
  purchasable: boolean;
  monthlyPrice: number | null;
  currency: string;
}

export interface Billing {
  plan: Plan;
  status: string;
  provider: string | null;
  currentPeriodEnd: string | null;
  cancelAtPeriodEnd: boolean;
  usage: { meter: string; used: number; limit: number | null; monthly: boolean }[];
}

export interface PersonProgress {
  userId: string;
  name: string;
  email: string;
  role: string;
  completed: number;
  overdue: number;
  courses: { courseId: string; percent: number; state: CourseState; overdue: boolean; completedAt: string | null; dueAt: string | null }[];
}

export interface ProgressReport {
  courses: { id: string; title: string; required: boolean; color: string }[];
  people: PersonProgress[];
  completionPercent: number;
}

export interface DemoPerson {
  key: string;
  name: string;
  email: string;
  companies: { id: string; name: string; role: Organization['role'] }[];
}

export interface DemoVisit {
  id: string;
  expiresAt: string;
  password: string;
  people: DemoPerson[];
}
