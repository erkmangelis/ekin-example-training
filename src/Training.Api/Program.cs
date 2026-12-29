var builder = WebApplication.CreateBuilder(args);

builder.AddApiDefaults();
builder.AddObservability();
builder.AddDatabase();
builder.AddEmail();
builder.AddJobs();
builder.AddStorage();
builder.AddIdentityAuth();
builder.Services.AddApiKeys();
builder.Services.AddTenancy();
builder.Services.AddCompliance();
builder.AddBilling();
builder.Services.AddScoped<AppEvents>();
builder.AddCourses();
builder.AddAi();
builder.AddGraphQLApi();
builder.Services.AddFiles();
builder.AddMedia();
builder.AddDemo();

var app = builder.Build();

app.UseApiDefaults();
app.UseDemoGuard();
app.UseWebApp();
app.MapHealthEndpoints();

var api = app.NewVersionedApi();
var v1 = api.MapVersionedGroup(ApiVersions.V1);
v1.MapVideoEndpoints();
v1.MapCourseEndpoints();
v1.MapAssistantEndpoints();
v1.MapFileEndpoints();
v1.MapMediaEndpoints();
v1.MapAiEndpoints();
v1.MapAuthEndpoints();
v1.MapApiKeyEndpoints();
v1.MapProfileEndpoints();
v1.MapOrganizationEndpoints();
v1.MapComplianceEndpoints();
v1.MapBillingEndpoints();
v1.MapDemoEndpoints(app.Configuration);

var admin = v1.MapGroup("/admin").WithTags("Admin");
admin.MapAuditAdminEndpoints();
admin.MapOrganizationAdminEndpoints();
admin.MapApprovalAdminEndpoints();
admin.MapBillingAdminEndpoints();
admin.MapImpersonationAdminEndpoints();
admin.MapJobAdminEndpoints();
admin.MapUserAdminEndpoints();
admin.MapAiAdminEndpoints();

app.MapMediaPlaylists();

app.MapGraphQLApi();

app.MapJobsDashboard();
app.MapWebAppFallback();

await app.PrepareDatabaseAsync();
await app.PrepareStorageAsync();
await app.RunAsync();
