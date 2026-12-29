using System.Text.Encodings.Web;
using Microsoft.Extensions.Options;

namespace Training.Api.Features.Courses;

/// <summary>The course emails. Like Ekin's <see cref="EmailTemplates"/>, every value is HTML-encoded.</summary>
internal sealed class CourseEmailTemplates(IOptions<EmailOptions> options)
{
    public EmailMessage CourseRequired(string to, string name, string company, string course, DateTimeOffset? dueAt, string timeZone, string? link)
    {
        var due = dueAt is { } at ? $" Please finish it by {LocalDate(at, timeZone)}." : "";
        var paragraphs = new[]
        {
            $"Hi {name},",
            $"{company} made the course \"{course}\" required for everyone.{due}",
            $"Sent by {options.Value.FromName} for {company}.",
        };
        return Render(to, $"Required course: {course}", paragraphs, link is null ? null : ("Open the course", link));
    }

    private static string LocalDate(DateTimeOffset at, string timeZone)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var found) ? found : TimeZoneInfo.Utc;
        return TimeZoneInfo.ConvertTime(at, zone).ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static EmailMessage Render(string to, string subject, string[] paragraphs, (string Label, string Url)? action)
    {
        var html = HtmlEncoder.Default;
        var text = string.Join("\n\n", paragraphs);
        var body = string.Concat(paragraphs.Select(paragraph => $"<p>{html.Encode(paragraph)}</p>"));
        if (action is { } link)
        {
            text += $"\n\n{link.Label}: {link.Url}";
            body += $"<p><a href=\"{html.Encode(link.Url)}\" style=\"display:inline-block;padding:10px 16px;background:#4338ca;color:#fff;border-radius:6px;text-decoration:none\">{html.Encode(link.Label)}</a></p>";
        }

        var htmlBody = $"""
            <!doctype html>
            <html>
            <body style="font-family: system-ui, sans-serif; line-height: 1.5; max-width: 560px; color: #1e1b4b">
            {body}
            </body>
            </html>
            """;
        return new EmailMessage(to, subject, text, htmlBody);
    }
}

/// <summary>What <see cref="RequiredCourseEmailJob"/> needs. <paramref name="RequiredSince"/> tells one requirement from a later one.</summary>
internal sealed record RequiredCourseEmail(Guid OrganizationId, Guid CourseId, DateTimeOffset RequiredSince);

/// <summary>Emails every member of the company that a course became required. Each email goes once, however often the job runs.</summary>
internal sealed class RequiredCourseEmailJob(
    TenantContext tenant,
    ICourseStore courses,
    CompanyPeople people,
    OrganizationDirectory directory,
    CourseEmailTemplates templates,
    IEmailTransport email,
    JobIdempotency idempotency,
    IOptions<TrainingOptions> options) : IJob<RequiredCourseEmail>
{
    public async Task RunAsync(RequiredCourseEmail args, CancellationToken cancellationToken)
    {
        // Settings and the name live in the main database: read them before entering the company,
        // whose database the scope's context talks to from then on.
        var settings = await directory.SettingsAsync(args.OrganizationId, cancellationToken);
        var company = await people.CompanyNameAsync(args.OrganizationId, cancellationToken) ?? "Your company";
        tenant.Enter(args.OrganizationId);
        var course = await courses.FindAsync(args.CourseId, cancellationToken);
        if (course is not { Required: true, Status: CourseStatus.Published } || course.RequiredSince != args.RequiredSince)
        {
            // No longer required, unpublished, or required again since: that newer job tells them.
            return;
        }

        var link = options.Value.AppUrl is { } app ? new Uri(app, $"learn/{course.Id}").ToString() : null;
        foreach (var person in await people.ListAsync(args.OrganizationId, cancellationToken))
        {
            await idempotency.RunOnceAsync(
                nameof(RequiredCourseEmailJob),
                $"{args.CourseId:N}:{args.RequiredSince.ToUnixTimeMilliseconds()}:{person.UserId}",
                token => email.SendAsync(templates.CourseRequired(person.Email, person.Name, company, course.Title, course.DueAt, settings.TimeZone ?? "UTC", link), token),
                cancellationToken);
        }
    }
}
