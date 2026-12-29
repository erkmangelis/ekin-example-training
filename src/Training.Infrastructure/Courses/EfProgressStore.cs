using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Training.Infrastructure.Courses;

/// <summary>What <see cref="EfProgressStore"/> needs from the database. The app's context implements it.</summary>
internal interface IProgressDbContext
{
    DbSet<LessonProgress> LessonProgress { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Whether the save failed on a unique index, which differs by database.</summary>
    bool IsUniqueViolation(DbUpdateException exception);
}

/// <summary>Lesson progress rows, in the company's database (the tenant filter keeps them to it).</summary>
internal sealed class EfProgressStore(IProgressDbContext db) : IProgressStore
{
    private readonly List<LessonProgress> _added = [];

    public Task<List<LessonProgress>> ForUserAsync(string userId, Guid? courseId, CancellationToken cancellationToken)
    {
        var rows = db.LessonProgress.AsNoTracking().Where(row => row.UserId == userId);
        if (courseId is { } course)
        {
            rows = rows.Where(row => row.CourseId == course);
        }

        return rows.ToListAsync(cancellationToken);
    }

    public Task<List<LessonProgress>> ForCoursesAsync(IReadOnlyCollection<Guid> courseIds, CancellationToken cancellationToken) =>
        db.LessonProgress.AsNoTracking().Where(row => courseIds.Contains(row.CourseId)).ToListAsync(cancellationToken);

    public async Task<LessonProgress> GetOrAddAsync(string userId, Guid courseId, Guid lessonId, CancellationToken cancellationToken)
    {
        var row = await db.LessonProgress.FirstOrDefaultAsync(item => item.UserId == userId && item.LessonId == lessonId, cancellationToken);
        if (row is null)
        {
            row = new LessonProgress { Id = Guid.CreateVersion7(), UserId = userId, CourseId = courseId, LessonId = lessonId };
            db.LessonProgress.Add(row);
            _added.Add(row);
        }

        return row;
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (db.IsUniqueViolation(exception) && _added.Count > 0)
        {
            // The member's other tab made the row first: apply this change to that row instead.
            var added = _added.ToList();
            _added.Clear();
            foreach (var mine in added)
            {
                db.LessonProgress.Entry(mine).State = EntityState.Detached;
                var theirs = await db.LessonProgress.FirstAsync(item => item.UserId == mine.UserId && item.LessonId == mine.LessonId, cancellationToken);
                theirs.WatchedPercent = Math.Max(theirs.WatchedPercent, mine.WatchedPercent);
                theirs.BestScore = mine.BestScore is null ? theirs.BestScore : Math.Max(theirs.BestScore ?? 0, mine.BestScore.Value);
                theirs.Attempts += mine.Attempts;
                theirs.CompletedAt ??= mine.CompletedAt;
                theirs.UpdatedAt = mine.UpdatedAt;
            }

            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        _added.Clear();
    }

    public Task RemoveCourseAsync(Guid courseId, CancellationToken cancellationToken) =>
        db.LessonProgress.Where(row => row.CourseId == courseId).ExecuteDeleteAsync(cancellationToken);
}

internal sealed class LessonProgressConfiguration : IEntityTypeConfiguration<LessonProgress>
{
    public void Configure(EntityTypeBuilder<LessonProgress> builder)
    {
        builder.ToTable("LessonProgress");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.UserId).HasMaxLength(450);
        // The organization comes first in each index: every query filters by it.
        builder.HasIndex(row => new { row.OrganizationId, row.UserId, row.LessonId }).IsUnique();
        builder.HasIndex(row => new { row.OrganizationId, row.CourseId });
    }
}
