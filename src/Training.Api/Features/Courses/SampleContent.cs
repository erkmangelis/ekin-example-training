namespace Training.Api.Features.Courses;

/// <summary>A sample lesson: its kind, title, minutes and text, and for a quiz its questions (the first option is right).</summary>
internal sealed record SampleLesson(LessonKind Kind, string Title, int Minutes, string Text, (string Prompt, string[] Options)[]? Questions = null, int VideoSeed = 0);

/// <summary>A sample course. <paramref name="RequiredDaysAgo"/> is when it was made required, with <paramref name="DueDays"/> to finish.</summary>
internal sealed record SampleCourse(
    string Title,
    string Summary,
    string Category,
    CourseLevel Level,
    string Color,
    bool Published,
    SampleLesson[] Lessons,
    int? DueDays = null,
    int? RequiredDaysAgo = null);

/// <summary>A person in a sample company, and how far they are: the share of each published course's lessons they finished.</summary>
internal sealed record SamplePerson(string Key, string Name, string Role, double[] Progress);

internal sealed record SampleCompany(string Name, SampleCourse[] Courses, SamplePerson[] People);

/// <summary>The sample companies, shared by the demo and the development seed. Made up; any likeness is chance.</summary>
internal static class SampleContent
{
    public static readonly SampleCompany Larkspur = new(
        "Larkspur Logistics",
        [
            new(
                "Warehouse safety essentials",
                "The rules that keep everyone on the warehouse floor safe: lifting, walkways, spills and what to do when something goes wrong.",
                "Safety",
                CourseLevel.Beginner,
                "amber",
                Published: true,
                [
                    new(LessonKind.Video, "Lifting without hurting your back", 4, "A short walk-through of the safe lift: feet apart, bend the knees, keep the load close, no twisting. Ask for a second person for anything over 23 kg.", VideoSeed: 1),
                    new(LessonKind.Reading, "Walkways, spills and the daily safety walk", 6, """
                        ## Keep walkways clear
                        Yellow lines mark the pedestrian walkways. Nothing is parked or stacked on them, not even for a minute. Pallets waiting to be put away go to the staging bays.

                        ## Spills
                        Stop, mark it, clean it. Put a yellow cone on any spill you see, then use the spill kit at the end of each aisle. Oil and battery acid are reported to the shift lead before cleaning.

                        ## The daily safety walk
                        Each shift lead walks the floor within the first 30 minutes of the shift and checks fire exits, extinguishers, the first aid boxes and the walkways. Problems go into the safety log the same day.
                        """),
                    new(LessonKind.Reading, "Reporting an accident or a near miss", 4, """
                        Every accident and every near miss is reported, the same day, in the safety log. A near miss is anything that could have hurt someone but did not: a falling box, a forklift that braked hard.

                        **Who to tell:** your shift lead first, then the safety officer, Daniel Ortiz. In an emergency call 112 before anything else.

                        Reports are never used to blame people. They are how we find the places where the next accident would happen.
                        """),
                    new(LessonKind.Quiz, "Check what you know", 3, "", [
                        ("A pallet is waiting to be put away. Where does it go?", ["The staging bay", "The walkway, if it is only for a minute", "Next to the fire exit"]),
                        ("You see an oil spill. What do you do first?", ["Put a cone on it and tell the shift lead", "Walk around it", "Mop it with water"]),
                        ("What is a near miss?", ["Something that could have hurt someone but did not", "An accident with only a small injury", "A late delivery"]),
                        ("When is an accident reported?", ["The same day", "At the end of the month", "Only if someone was hurt"]),
                    ]),
                ],
                DueDays: 14,
                RequiredDaysAgo: 20),
            new(
                "Information security basics",
                "Phishing, passwords and what to do with customer data. Twenty minutes that save us from the most common attacks.",
                "Compliance",
                CourseLevel.Beginner,
                "indigo",
                Published: true,
                [
                    new(LessonKind.Reading, "Spotting a phishing email", 6, """
                        Most attacks start with an email. Before you click a link or open a file, check:

                        - **The sender's address**, not just the name. `larkspur-logistics.co` is not `larkspur.example`.
                        - **Urgency.** "Your account closes today" and "the CEO needs gift cards" are classic tricks.
                        - **Links.** Hover first. If the address is not one you know, do not click.

                        Forward anything suspicious to security@larkspur.example and delete it. You will never be in trouble for reporting a real email by mistake.
                        """),
                    new(LessonKind.Reading, "Passwords and two-factor sign-in", 5, """
                        Use a password manager; the company pays for one. Every account gets its own long password, at least 14 characters.

                        Turn on two-factor sign-in everywhere it is offered. Never share a code you receive by text or in the authenticator app, not even with IT: we will never ask for one.

                        If you think a password leaked, change it right away and tell IT.
                        """),
                    new(LessonKind.Reading, "Customer data", 4, """
                        Customer addresses and phone numbers are used for deliveries only. They are never copied to personal phones, USB sticks or private email.

                        Printed delivery notes go in the locked shredding bins, not the paper recycling.
                        """),
                    new(LessonKind.Quiz, "Security quiz", 3, "", [
                        ("An email from the CEO asks you to buy gift cards urgently. What do you do?", ["Forward it to security and delete it", "Buy them quickly", "Reply and ask why"]),
                        ("IT calls and asks for your two-factor code. What do you do?", ["Refuse: IT never asks for codes", "Read it out", "Send it by email instead"]),
                        ("Where do printed delivery notes go?", ["The locked shredding bins", "The paper recycling", "Home, to read later"]),
                    ]),
                ],
                DueDays: 30,
                RequiredDaysAgo: 5),
            new(
                "Forklift operator refresher",
                "A yearly refresher for licensed forklift drivers: the pre-use check, loads and speed inside the building.",
                "Operations",
                CourseLevel.Intermediate,
                "teal",
                Published: true,
                [
                    new(LessonKind.Video, "The pre-use check", 5, "Before every shift: tyres, forks, chains, hydraulics, horn, lights and the seat belt. A truck that fails the check is tagged out and reported.", VideoSeed: 2),
                    new(LessonKind.Reading, "Loads and stability", 6, """
                        Every truck has a load plate. Never lift more than it says, and remember that the limit drops when the load sits further out on the forks or higher up.

                        Travel with the forks low, about 15 cm from the floor, and tilted back. Drive in reverse when the load blocks your view.

                        Inside the building the limit is walking speed. Sound the horn at every crossing and blind corner.
                        """),
                    new(LessonKind.Quiz, "Refresher quiz", 2, "", [
                        ("How high are the forks when travelling with a load?", ["About 15 cm, tilted back", "As high as possible", "Level with your eyes"]),
                        ("The load blocks your view. What do you do?", ["Drive in reverse", "Drive faster to get it done", "Ask someone to sit on the forks"]),
                    ]),
                ]),
            new(
                "Handling customer calls",
                "How we answer the phone, handle complaints and promise only what we can deliver.",
                "Customer service",
                CourseLevel.Beginner,
                "rose",
                Published: false,
                [
                    new(LessonKind.Reading, "The first ten seconds", 4, "Greet the caller with the company name and your first name. Listen to the whole question before you answer."),
                ]),
        ],
        [
            new("maya", "Maya Chen", OrganizationRoles.Owner, [1, 0.25, 0]),
            new("daniel", "Daniel Ortiz", OrganizationRoles.Admin, [1, 1, 1]),
            new("priya", "Priya Natarajan", OrganizationRoles.Member, [0.5, 0, 0]),
            new("tom", "Tom Becker", OrganizationRoles.Member, [1, 1, 0.34]),
            new("aisha", "Aisha Bello", OrganizationRoles.Member, [0.25, 0.75, 0]),
            new("lukas", "Lukas Novak", OrganizationRoles.Member, [0, 0, 0]),
        ]);

    public static readonly SampleCompany Juniper = new(
        "Juniper Dental Clinics",
        [
            new(
                "Patient privacy",
                "What counts as patient information, who may see it, and how we talk about patients at the front desk.",
                "Compliance",
                CourseLevel.Beginner,
                "violet",
                Published: true,
                [
                    new(LessonKind.Reading, "What is patient information?", 5, """
                        Anything that tells who a patient is or what treatment they had: names, dates of birth, X-rays, appointment times, even the fact that someone is a patient here.

                        Only people who treat the patient, or handle their booking and billing, may open their record. Curiosity is not a reason, also not for colleagues or famous patients.
                        """),
                    new(LessonKind.Quiz, "Privacy check", 2, "", [
                        ("May you open a colleague's record to check their next appointment?", ["No, only if you treat or book them", "Yes, colleagues do not mind", "Yes, if you are curious"]),
                    ]),
                ],
                DueDays: 21,
                RequiredDaysAgo: 3),
            new(
                "Sterilising instruments",
                "The steps from a used instrument to a sterile one, and how we prove each cycle worked.",
                "Clinical",
                CourseLevel.Intermediate,
                "emerald",
                Published: true,
                [
                    new(LessonKind.Video, "From tray to autoclave", 4, "Clean, inspect, pack, sterilise, store: the five steps every instrument goes through, and the indicator strip that proves a cycle reached temperature.", VideoSeed: 3),
                    new(LessonKind.Reading, "The cycle log", 3, "Every autoclave cycle is logged with its number, the indicator result and your initials. A failed indicator means the whole load is cleaned and sterilised again."),
                ]),
        ],
        [
            new("elena", "Elena Rossi", OrganizationRoles.Owner, [1, 1]),
            new("priya", "Priya Natarajan", OrganizationRoles.Member, [0, 0.5]),
            new("samuel", "Samuel Reed", OrganizationRoles.Member, [1, 0]),
        ]);

    public static readonly SampleCompany[] Companies = [Larkspur, Juniper];
}
