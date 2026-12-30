# What the training platform must do

Written before looking at Ekin's options, so the product decides and the template has to fit.

Training Hub is an online training platform sold to companies as a service (SaaS). A company signs
up, uploads its own training videos and documents, builds courses from them, and its staff take
the courses and ask questions about them. Think of a 50 to 500 person company that onboards people
every month and has to prove that everyone took the safety and compliance courses.

## Who uses it

- **Staff** (learners) of a company. They are invited by email, sign in, see the courses their
  company published, the ones they must take first, watch videos, read lessons, take quizzes, and
  ask the assistant questions about the material.
- **Admins** of a company (HR, team leads). Everything staff do, plus create and edit courses,
  upload videos, mark courses as required with a deadline, invite people and read the progress report.
- **The owner** (the person who signed the company up). An admin who also pays.

## Must have

1. **Each company in its own database.** Larger customers' security reviews ask for it: their
   courses, videos, staff progress and questions must not sit in tables shared with other
   companies, and must be removable as a whole. A person can belong to more than one company.
2. **Roles.** Owner, admin, member, checked on the server for every action.
3. **Courses.** Title, summary, category, level, cover colour, draft or published, and an ordered
   list of lessons. Lessons come in different shapes: a **video** (an uploaded file, with a short
   description), a **reading** (formatted text), or a **quiz** (questions with options, one right
   answer each, and a pass mark). New lesson kinds will come later, so the stored shape must not
   need a schema change for each.
4. **Video processing.** An admin uploads a video (MP4, MOV, WebM). It is converted in the
   background into a stream that plays well on slow connections, with a poster image; the admin sees
   the progress. Videos are played only by people of that company, through links that expire.
5. **Progress.** A reading is done when the learner marks it; a video when they watched most of it;
   a quiz when they pass it. Each learner sees their progress per course; a course is complete when
   every lesson is. Admins see a report of every person against every published course.
6. **Required courses.** An admin marks a course required, with a number of days to finish it. A
   learner's home page lists required courses first, with their due date, and overdue ones stand out.
7. **Ask the assistant.** A learner asks a question in plain words. The answer comes only from the
   company's own published lessons and names the lessons it used, so the learner can go and check.
   When the lessons hold nothing relevant, it says so instead of guessing.
8. **A flexible read API.** The catalogue, a learner's progress and the report are read through one
   query endpoint where the client picks the fields it needs (the web app and future mobile apps
   want different shapes). Writes go through the ordinary REST API.
9. **Paid plans, paid by card.** Free: 10 people, 3 courses, 500 MB of video, 50 questions a month.
   Team: 100 people, unlimited courses, 20 GB, 2,000 questions, 49 a month. Business: unlimited
   people, 200 GB, 20,000 questions, 199 a month. Limits are enforced on the server with a clear
   error that names the limit. The owner pays through a real payment provider's hosted checkout (test
   mode is fine); without provider keys the app falls back to a simulated payment that goes through the
   same steps.
10. **Email.** Invitations, and an email to everyone when a course is made required.
11. **Security basics.** No access to another company's data by guessing ids; members never see
    drafts or edit courses; quiz answers are never sent to the learner before they answer.

## Nice to have (left out unless free)

Certificates, reminders before a deadline, comments under lessons, course translations, SCORM
import, groups and assigning courses to some people only, learning paths.

## Out of scope

Live classes, a mobile app, HR system integrations, a marketplace of courses.

## Non-functional

- Tryable: a visitor gets a private copy of two sample companies that resets when they leave.
- Lean but polished web app; the back end is what this example tests.
- Normal hosting: one API container, PostgreSQL, S3-compatible storage, a small local model for the
  assistant (no data leaves the box).
