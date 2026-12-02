using PointsHub.Application.Abstractions;
using PointsHub.Application.Common;
using PointsHub.Domain.Catalogue;
using PointsHub.Domain.Earning;
using Microsoft.EntityFrameworkCore;

namespace PointsHub.Application.Catalogue;

public sealed record CategoryDto(int Id, string Code, string Name, IReadOnlyList<string> ActiveRules);

public sealed record CreateCategoryRequest(string? Code, string? Name);

public sealed record RenameCategoryRequest(string? Name);

public sealed record CategoryQuery(string? Search = null, int? Page = null, int? PageSize = null) : IPagedQuery;

public sealed class CategoryService(IAppDbContext db)
{
    public static ValidationResult Validate(CreateCategoryRequest request) => new ValidationBuilder()
        .Code(request.Code, "code", Category.CodeMaxLength)
        .Required(request.Name, "name", Category.NameMaxLength)
        .Build();

    public static ValidationResult Validate(RenameCategoryRequest request) => new ValidationBuilder()
        .Required(request.Name, "name", Category.NameMaxLength)
        .Build();

    public static ValidationResult Validate(CategoryQuery query) => new ValidationBuilder()
        .Optional(query.Search, "search", Codes.SearchMaxLength)
        .Paging(query)
        .Build();

    public async Task<PagedResult<CategoryDto>> ListAsync(CategoryQuery query, CancellationToken cancellationToken)
    {
        Validate(query).ThrowIfInvalid();

        var categories = db.Categories.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = SearchPattern.Contains(query.Search);
            categories = categories.Where(c =>
                EF.Functions.Like(c.Code, pattern, SearchPattern.EscapeCharacter)
                || EF.Functions.Like(c.Name, pattern, SearchPattern.EscapeCharacter));
        }

        var page = await categories.OrderBy(c => c.Code).ToPagedResultAsync(query, cancellationToken);
        var rules = await ActiveRulesAsync(page.Items.Select(c => c.Id).ToList(), cancellationToken);
        return new PagedResult<CategoryDto>(page.Items.Select(c => ToDto(c, rules)).ToList(), page.Page, page.PageSize, page.TotalCount);
    }

    public async Task<CategoryDto> GetAsync(int id, CancellationToken cancellationToken)
    {
        var category = await db.Categories.AsNoTracking().FindRequiredAsync(id, Category.EntityName, cancellationToken);
        return ToDto(category, await ActiveRulesAsync([id], cancellationToken));
    }

    public async Task<CategoryDto> CreateAsync(CreateCategoryRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var category = new Category(request.Code!, request.Name!);
        if (await db.Categories.AnyAsync(c => c.Code == category.Code, cancellationToken))
        {
            throw new ConflictException($"Category code {category.Code} is already in use.");
        }

        db.Categories.Add(category);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(category, await ActiveRulesAsync([category.Id], cancellationToken));
    }

    public async Task<CategoryDto> RenameAsync(int id, RenameCategoryRequest request, CancellationToken cancellationToken)
    {
        Validate(request).ThrowIfInvalid();

        var category = await db.Categories.FindRequiredAsync(id, Category.EntityName, cancellationToken);
        category.Rename(request.Name!);
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(category, await ActiveRulesAsync([id], cancellationToken));
    }

    private async Task<ILookup<int, string>> ActiveRulesAsync(IReadOnlyCollection<int> categoryIds, CancellationToken cancellationToken)
    {
        var rules = await db.EarningRules.AsNoTracking()
            .Where(r => r.Status == RuleStatus.Active && r.CategoryId != null && categoryIds.Contains(r.CategoryId.Value))
            .OrderBy(r => r.Code)
            .Select(r => new { CategoryId = r.CategoryId!.Value, r.Code })
            .ToListAsync(cancellationToken);
        return rules.ToLookup(r => r.CategoryId, r => r.Code);
    }

    private static CategoryDto ToDto(Category category, ILookup<int, string> rules) =>
        new(category.Id, category.Code, category.Name, rules[category.Id].ToList());
}
