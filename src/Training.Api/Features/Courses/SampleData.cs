using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Training.Api.Features.Courses;

/// <summary>
/// Makes the sample companies through the same code paths as the app: each one gets its own database,
/// its courses go into that database's document store, its videos through <see cref="CompanyVideos"/>
/// and the real conversion job, and its published lessons reach the assistant the normal way. The
/// development seed and the demo both use it.
/// </summary>
internal sealed partial class SampleData(
    IServiceScopeFactory scopes,
    TenantDatabases databases,
    IOptions<MediaOptions> mediaOptions,
    TimeProvider time,
    ILogger<SampleData> logger)
{
    private static readonly SemaphoreSlim _videoGate = new(1, 1);

    /// <summary>
    /// Makes an account for each person of <paramref name="company"/> that has no account under
    /// <paramref name="emailFor"/> yet. Without a password they cannot sign in: they only fill the report.
    /// </summary>
    public async Task<Dictionary<string, string>> EnsurePeopleAsync(
        SampleCompany company, Func<SamplePerson, string> emailFor, string? password, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var person in company.People)
        {
            var email = emailFor(person);
            var user = await users.FindByEmailAsync(email);
            if (user is null)
            {
                user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
                var created = password is null ? await users.CreateAsync(user) : await users.CreateAsync(user, password);
                if (!created.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"Could not create a sample person: {string.Join("; ", created.Errors.Select(error => error.Description))}");
                }

                db.UserProfiles.Add(new UserProfile { UserId = user.Id, DisplayName = person.Name });
                await db.SaveChangesAsync(cancellationToken);
            }

            ids[person.Key] = user.Id;
        }

        return ids;
    }

    /// <summary>
    /// Makes <paramref name="company"/> with the people in <paramref name="people"/> (sample key to
    /// user id; people left out are skipped) and returns its id. <paramref name="prepareDatabase"/>
    /// makes the company's database; by default it is migrated like a company made in the app.
    /// </summary>
    public async Task<Guid> CreateCompanyAsync(
        SampleCompany company,
        IReadOnlyDictionary<string, string> people,
        CancellationToken cancellationToken,
        Func<string, CancellationToken, Task>? prepareDatabase = null)
    {
        var now = time.GetUtcNow();
        var id = Guid.CreateVersion7(now);
        var databaseName = databases.NameFor(id);
        if (prepareDatabase is null)
        {
            await databases.MigrateAsync(new TenantDatabase(databaseName), cancellationToken);
        }
        else
        {
            await prepareDatabase(databaseName, cancellationToken);
        }

        var members = company.People.Where(person => people.ContainsKey(person.Key)).ToList();
        var owner = members.FirstOrDefault(person => person.Role == OrganizationRoles.Owner)
            ?? throw new ArgumentException("The sample company needs its owner.", nameof(people));
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Organizations.Add(new Organization { Id = id, Name = company.Name, DatabaseName = databaseName });
            foreach (var person in members)
            {
                db.Memberships.Add(new Membership { OrganizationId = id, UserId = people[person.Key], Role = person.Role, JoinedAt = now.AddDays(-45) });
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        await using (var scope = scopes.CreateAsyncScope())
        {
            var services = scope.ServiceProvider;
            services.GetRequiredService<TenantContext>().Enter(id, OrganizationRoles.Owner);
            var store = services.GetRequiredService<ICourseStore>();
            var events = services.GetRequiredService<ICourseEvents>();
            var videos = services.GetRequiredService<CompanyVideos>();
            var db = services.GetRequiredService<AppDbContext>();
            var published = 0;
            foreach (var sample in company.Courses)
            {
                var course = await BuildAsync(sample, people[owner.Key], videos, now, cancellationToken);
                await store.AddAsync(course, cancellationToken);
                if (course.Status != CourseStatus.Published)
                {
                    continue;
                }

                await events.PublishedAsync(course, [], cancellationToken);
                foreach (var person in members)
                {
                    var share = published < person.Progress.Length ? person.Progress[published] : 0;
                    AddProgress(db, people[person.Key], course, share, now);
                }

                published++;
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        LogCompanyCreated(logger, id, company.Courses.Length);
        return id;
    }

    private async Task<Course> BuildAsync(SampleCourse sample, string authorId, CompanyVideos videos, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var course = new Course
        {
            Id = Guid.CreateVersion7(now),
            Title = sample.Title,
            Summary = sample.Summary,
            Category = sample.Category,
            Level = sample.Level,
            Color = sample.Color,
            Status = sample.Published ? CourseStatus.Published : CourseStatus.Draft,
            AuthorId = authorId,
            CreatedAt = now.AddDays(-40),
            UpdatedAt = now.AddDays(-30),
            PublishedAt = sample.Published ? now.AddDays(-30) : null,
        };
        if (sample.DueDays is { } dueDays)
        {
            course.Required = true;
            course.DueDays = dueDays;
            course.RequiredSince = now.AddDays(-(sample.RequiredDaysAgo ?? 0));
        }

        foreach (var lesson in sample.Lessons)
        {
            var built = new Lesson { Id = Guid.CreateVersion7(now), Kind = lesson.Kind, Title = lesson.Title, Minutes = lesson.Minutes, Text = lesson.Text.Trim() };
            foreach (var (prompt, options) in lesson.Questions ?? [])
            {
                // The samples list the right option first; spread the answers out.
                var answer = (built.Questions.Count + lesson.Title.Length) % options.Length;
                var shuffled = options.Skip(1).ToList();
                shuffled.Insert(answer, options[0]);
                built.Questions.Add(new QuizQuestion { Id = Guid.CreateVersion7(now), Prompt = prompt, Options = shuffled, Answer = answer });
            }

            if (lesson.Kind == LessonKind.Video)
            {
                var path = await SampleVideoAsync(lesson.VideoSeed, cancellationToken);
                await using var content = File.OpenRead(path);
                var added = await videos.AddAsync(content, $"{Slug(lesson.Title)}.mp4", "video/mp4", authorId, cancellationToken);
                built.MediaId = added.Asset?.Id ?? throw new InvalidOperationException($"The sample video was refused: {added.Refusal}");
            }

            course.Lessons.Add(built);
        }

        return course;
    }

    private static void AddProgress(AppDbContext db, string userId, Course course, double share, DateTimeOffset now)
    {
        var done = (int)Math.Round(share * course.Lessons.Count, MidpointRounding.AwayFromZero);
        for (var index = 0; index < done; index++)
        {
            var lesson = course.Lessons[index];
            var finished = now.AddDays(-(done - index) * 2).AddHours(-3 - index);
            db.LessonProgress.Add(new LessonProgress
            {
                Id = Guid.CreateVersion7(finished),
                UserId = userId,
                CourseId = course.Id,
                LessonId = lesson.Id,
                WatchedPercent = lesson.Kind == LessonKind.Video ? 100 : 0,
                BestScore = lesson.Kind == LessonKind.Quiz ? 100 - (userId.Length + index) % 3 * 25 / 2 : null,
                Attempts = lesson.Kind == LessonKind.Quiz ? 1 : 0,
                CompletedAt = finished,
                UpdatedAt = finished,
            });
        }
    }

    /// <summary>
    /// A short sample clip made by FFmpeg from a gradient and silence (no file from anywhere else),
    /// kept in the temp folder so each visitor's copy reuses it.
    /// </summary>
    private async Task<string> SampleVideoAsync(int seed, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Path.GetTempPath(), "training-samples");
        var path = Path.Combine(folder, $"lesson-{seed}.mp4");
        if (File.Exists(path))
        {
            return path;
        }

        await _videoGate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(path))
            {
                return path;
            }

            Directory.CreateDirectory(folder);
            string[][] palettes = [["0x1e3a8a", "0x0d9488"], ["0xb45309", "0x7c2d12"], ["0x0f766e", "0x1d4ed8"], ["0x6d28d9", "0xbe185d"]];
            var colors = palettes[seed % palettes.Length];
            var partial = path + ".part.mp4";
            List<string> arguments =
            [
                "-hide_banner", "-nostdin", "-y",
                "-f", "lavfi", "-i", $"gradients=s=1280x720:r=25:c0={colors[0]}:c1={colors[1]}:speed=0.015:seed={seed}",
                "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo",
                "-t", "8",
                "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p",
                "-c:a", "aac", "-b:a", "64k",
                "-movflags", "+faststart",
                partial,
            ];
            var result = await FfmpegRunner.RunAsync(mediaOptions.Value.FfmpegPath, arguments, folder, null, cancellationToken);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException($"FFmpeg could not make the sample video: {result.ErrorTail}");
            }

            File.Move(partial, path, overwrite: true);
            return path;
        }
        finally
        {
            _videoGate.Release();
        }
    }

    private static string Slug(string title) =>
        string.Join('-', title.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => new string([.. word.Where(char.IsLetterOrDigit)])));

    [LoggerMessage(Level = LogLevel.Information, Message = "Sample company {OrganizationId} created with {Courses} courses.")]
    private static partial void LogCompanyCreated(ILogger logger, Guid organizationId, int courses);
}
