using Azunt.AttachmentManagement;
using Azunt.BundleManagement;
using Azunt.EmployeeManagement;
using Azunt.DivisionManagement;
using Azunt.Endpoints;
using Azunt.FileManagement;
using Azunt.Infrastructures;
using Azunt.Initializers;
using Azunt.InstructionManagement;
using Azunt.Models.Enums;
using Azunt.NoteManagement;
using Azunt.ReasonManagement;
using Azunt.ResourceManagement;
using Azunt.Services;
using Azunt.Services.Terminology;
using Azunt.TenantSettingManagement;
using Azunt.Web.Components.Pages.Notes.Services;
using Azunt.Web.Infrastructure.Extensions;
using Azunt.Web.Infrastructures.Auth;
using Azunt.Web.Policies;
using Azunt.Web.Services;
using Azunt.Web.Services.Interfaces;
using Azunt.Web.Settings;
using Blazored.Toast;
using Dalbodre.Infrastructures.Cores;
using DotNetNote.Models;
using DotNetSaleCore.Models;
using Hawaso.Areas.Identity;
using Hawaso.Endpoints;
using Hawaso.Extensions.BriefingLogs;
using Hawaso.Extensions.Libraries;
using Hawaso.Extensions.Memos;
using Hawaso.Infrastructures;
using Hawaso.Infrastructures.All.Identity;
using Hawaso.Infrastructures.Reports;
using Hawaso.Infrastructures.Tenants;
using Hawaso.Models.CommonValues;
using Hawaso.Models.Notes;
using Hawaso.Services;
using Hawaso.Services.Interfaces;
using Hawaso.Settings;
using Hawaso.Components.Pages.VendorPages.Models;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.FluentUI.AspNetCore.Components;
using NoticeApp.Models;
using ReplyApp.Managers;
using Serilog;
using Serilog.Sinks.MSSqlServer;
using Stripe;
using System.Net.Http.Headers;
using System.Security.Claims;
using VisualAcademy;
using VisualAcademy.Components.Pages.ApplicantsTransfers;
using VisualAcademy.Models.BannedTypes;
using VisualAcademy.Models.Departments;
using VisualAcademy.Models.Replys;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

// Bootstrap a fresh LocalDB database before any service registration opens a SQL connection.
// Keep production and remote SQL Server initialization unchanged.
if (builder.Environment.IsDevelopment() &&
    builder.Configuration.GetValue<bool>("Database:InitializeOnStartup"))
{
    var sqlConnectionString = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
    if (sqlConnectionString.DataSource.StartsWith(@"(localdb)\", StringComparison.OrdinalIgnoreCase))
    {
        var bootstrapOptions = new DbContextOptionsBuilder<Hawaso.Data.ApplicationDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        await using var bootstrapContext = new Hawaso.Data.ApplicationDbContext(bootstrapOptions);
        await bootstrapContext.Database.EnsureCreatedAsync();
    }
}

builder.Services.Configure<StripeSettings>(builder.Configuration.GetSection("Stripe"));

builder.Services.AddScoped<SitePageRouteSyncService>();

#region GlobalAdministrators Policy 설정
// GlobalAdministrators 이메일 목록 읽기
// - appsettings.json의 "AuthorizationSettings:GlobalAdministrators" 배열을 읽어옵니다.
// - 값이 없으면 빈 리스트로 초기화하여 NullReferenceException을 방지합니다.
var globalAdminEmails = builder.Configuration.GetSection("AuthorizationSettings:GlobalAdministrators").Get<List<string>>() ?? new List<string>();
#endregion

#region Authorization Policy Configuration
// 정책 기반 권한 설정
// 참조: https://dul.me/docs/aspnet/core/security/add-authorization-policies/

// 애플리케이션의 권한 정책(Policy)들을 정의합니다.
builder.Services.AddAuthorization(options =>
{
    // "AdminOnly" 정책:
    // - "Administrators" 역할을 가진 사용자만 접근 허용
    options.AddPolicy("AdminOnly", policy =>
        policy.RequireRole("Administrators"));

    // "ManagerOnly" 정책:
    // - "Managers" 역할을 가진 사용자만 접근 허용
    options.AddPolicy("ManagerOnly", policy =>
        policy.RequireRole("Managers"));

    #region GlobalAdministrators Policy 설정
    // "GlobalAdministrators" 정책 정의
    // - 조건 1: "Administrators" 역할(Role)에 속해야 함
    // - 조건 2: 이메일(ClaimTypes.Email)이 globalAdminEmails 리스트에 포함되어야 함
    options.AddPolicy("GlobalAdministrators", policy =>
        policy.RequireAssertion(context =>
            context.User.IsInRole("Administrators") &&
            context.User.HasClaim(c =>
                c.Type == ClaimTypes.Email &&
                globalAdminEmails.Contains(c.Value, StringComparer.OrdinalIgnoreCase))
        )
    );
    #endregion
});
#endregion

var services = builder.Services;
var Configuration = builder.Configuration;

#region Terminology
// Terminology 설정 바인딩
builder.Services.Configure<TerminologySettings>(builder.Configuration);
// Terminology 서비스 등록
builder.Services.AddSingleton<ITerminologyService, TerminologyService>();
#endregion

builder.Services.AddHttpContextAccessor();

services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(
        Configuration.GetConnectionString("DefaultConnection"),
        options => options.EnableRetryOnFailure()));

// ASP.NET Core Identity 설정
services.AddIdentity<ApplicationUser, ApplicationRole>(options =>
{
    options.SignIn.RequireConfirmedAccount = false;
    options.SignIn.RequireConfirmedEmail = false;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultUI()
.AddDefaultTokenProviders();

services.Configure<IdentityOptions>(options =>
{
    options.Password.RequiredLength = 4;
});

services.ConfigureApplicationCookie(options =>
{
    options.AccessDeniedPath = "/Identity/Account/AccessDenied";

    // 로그인 유지 시간: 30분
    options.ExpireTimeSpan = TimeSpan.FromMinutes(30);

    options.LoginPath = "/Identity/Account/Login";
    options.LogoutPath = "/Identity/Account/Logout";
    options.ReturnUrlParameter = CookieAuthenticationDefaults.ReturnUrlParameter;

    // SlidingExpiration = true 이면
    // - 사용자가 30분 안에 계속 요청을 보내면 만료 시간이 밀립니다.
    // - 정확히 로그인 후 30분에 무조건 끊고 싶으면 false 로 바꾸면 됩니다.
    options.SlidingExpiration = true;

    // 1) 리다이렉트 커스터마이징 (/auth/ping은 401만)
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/auth/ping"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };

    // 2) 쿠키 재발급(슬라이딩) 커스터마이징
    options.Events.OnValidatePrincipal = context =>
    {
        // /auth/ping 에 대해서는 SlidingExpiration으로 인한 재발급(갱신)을 막는다
        if (context.Request.Path.StartsWithSegments("/auth/ping"))
        {
            context.ShouldRenew = false;
        }

        return Task.CompletedTask;
    };
});

services.AddTransient<Microsoft.AspNetCore.Identity.UI.Services.IEmailSender, Hawaso.Areas.Identity.Services.EmailSender>();

services.AddControllersWithViews();
services.AddOpenApi();
services.AddHealthChecks().AddCheck("self", () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy(), tags: ["live"]);
services.AddRazorPages();
services.AddServerSideBlazor()
    .AddCircuitOptions(options => { options.DetailedErrors = true; });

// CORS 설정
services.AddCors(options =>
{
    options.AddPolicy("AllowAnyOrigin",
        builder => builder.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());
});

// HttpClient 등록
builder.Services.AddHttpClient();

// Fluent UI Blazor library add: 반드시 AddHttpClient() 확장 메서드 다음에 위치할 것
builder.Services.AddFluentUIComponents();

builder.Services.AddScoped<ApplicantUploadService>();

services.AddScoped<AuthenticationStateProvider, RevalidatingIdentityAuthenticationStateProvider<ApplicationUser>>();
services.AddDatabaseDeveloperPageExceptionFilter();
services.AddSingleton<WeatherForecastService>();

// Division examples moved from Hawaso.Web (local EF Core and NuGet versions).
Hawaso.Components.Pages.DivisionPages.Models.DivisionServicesRegistrationExtensions
    .AddHawasoDivisionTeachingRepository(services, connectionString!);
services.AddDependencyInjectionContainerForDivisionApp(connectionString!, RepositoryMode.EfCore);
services.AddTransient<Azunt.DivisionManagement.DivisionDbContextFactory>();

services.Configure<DotNetNoteSettings>(Configuration.GetSection("DotNetNoteSettings"));

services.AddDbContext<DotNetNoteContext>(options =>
    options.UseSqlServer(Configuration.GetConnectionString("DefaultConnection")));

services.AddDbContext<DotNetNote.Models.NoteDbContext>(options =>
    options.UseSqlServer(Configuration.GetConnectionString("DefaultConnection")));

#region Changes 테이블 생성 
//var schemaEnhancerChanges = new TenantSchemaEnhancerCreateChangesTable(connectionString);
//schemaEnhancerChanges.CreateChangesTable();
#endregion

#region DailyLogs 테이블 생성 및 컬럼 확인
var dailyLogsConnectionString =
    Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string 'DefaultConnection' is not configured.");

var dailyLogsTableEnhancer =
    new DailyLogsTableEnhancer(dailyLogsConnectionString);

dailyLogsTableEnhancer.EnsureDailyLogsTable();
#endregion

// 의존성 주입 컨테이너 설정
DependencyInjectionContainer(services);

services.AddTransient<IFileStorageManager, ReplyAppFileStorageManager>();

services.AddDependencyInjectionContainerForPurgeApp(Configuration.GetConnectionString("DefaultConnection"));

// 의존성 주입 메서드 정의
void DependencyInjectionContainer(IServiceCollection services)
{
    services.AddSingleton<IConfiguration>(Configuration);

    services.AddTransient<Hawaso.Models.Notes.INoteRepository, Hawaso.Models.Notes.NoteRepository>();
    services.AddTransient<INoteCommentRepository, NoteCommentRepository>();

    services.AddDbContext<HawasoDbContext>(options =>
        options.UseSqlServer(Configuration.GetConnectionString("DefaultConnection")), ServiceLifetime.Transient);

    services.AddDbContext<CommonValueDbContext>(options =>
        options.UseSqlServer(Configuration.GetConnectionString("DefaultConnection")));

    services.AddTransient<ICommonValueRepository, CommonValueRepository>();

    // ManufacturerApp 관련 의존성 주입
    services.AddDependencyInjectionContainerForManufacturer(Configuration.GetConnectionString("DefaultConnection"));

    // Blazored.Toast
    services.AddBlazoredToast();

    // MemoApp 관련 의존성 주입
    services.AddDependencyInjectionContainerForMemoApp(Configuration.GetConnectionString("DefaultConnection"));

    // Upload Feature
    services.AddDiForLibries(Configuration.GetConnectionString("DefaultConnection"));
    services.AddDiForBriefingLogs(Configuration.GetConnectionString("DefaultConnection"));

    // ArchiveApp 관련 의존성 주입
    services.AddDependencyInjectionContainerForArchiveApp(Configuration.GetConnectionString("DefaultConnection"));

    #region VisualAcademy.Models.Departments.dll 
    // DepartmentApp 관련 의존성 주입
    services.AddDependencyInjectionContainerForDepartmentApp(Configuration.GetConnectionString("DefaultConnection"));
    #endregion

    builder.Services.AddDependencyInjectionContainerForBannedTypeApp(connectionString);

    /// <summary>
    /// 공지사항(NoticeApp) 관련 의존성(종속성) 주입 관련 코드만 따로 모아서 관리 
    /// </summary>
    services.AddDependencyInjectionContainerForNoticeApp(Configuration["ConnectionStrings:DefaultConnection"]);

    //services.AddDependencyInjectionContainerForReasonApp(connectionString, RepositoryMode.EfCore);
    services.AddDependencyInjectionContainerForReasonApp(
    connectionString,
    ReasonServicesRegistrationExtensions.RepositoryMode.EfCore);
    services.AddTransient<ReasonAppDbContextFactory>();

    var defaultConnectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    builder.Services.AddDependencyInjectionContainerForInstructionApp(defaultConnectionString, InstructionRepositoryMode.EfCoreSqlServer);

    #region ResourceManagement 
    // Resource 모듈 등록
    services.AddDependencyInjectionContainerForResourceApp(connectionString, Azunt.Models.Enums.RepositoryMode.EfCore);
    services.AddTransient<ResourceAppDbContextFactory>();
    #endregion

    services.AddScoped<IEmployeeLicenseNumberService, EmployeeLicenseNumberService>();
    services.AddScoped<IVendorEmployeeLicenseNumberService, VendorEmployeeLicenseNumberService>();
    services.AddScoped<IVendorLicenseNumberService, VendorLicenseNumberService>();
}

// DotNetSaleCore 관련 의존성 주입
AddDependencyInjectionContainerForDotNetSaleCore(services, Configuration);

// 데이터베이스 초기화 및 마이그레이션
try
{
    await DatabaseHelper.AddOrUpdateRegistrationDate(connectionString);
}
catch (Exception)
{
}

#region Semantic Kernel
builder.Services.AddKernel();

var aiConfig = builder.Configuration.GetSection("SmartComponents");
//builder.Services.AddAzureOpenAIChatCompletion(
//    deploymentName: aiConfig["DeploymentName"],
//    endpoint: aiConfig["Endpoint"],
//    new DefaultAzureCredential()); 
#endregion

services.AddDependencyInjectionContainerForVendorPermanentDelete(connectionString);

services.AddTransient<ITwilioSender, TwilioSender>();

services.AddTransient<IMailchimpEmailSender, MailchimpEmailSender>();

var defaultConnStr = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("DefaultConnection is missing in configuration.");

builder.Services.AddDependencyInjectionContainerForFileApp(defaultConnStr);
builder.Services.AddTransient<FileAppDbContextFactory>();

builder.Services.AddScoped<IFileStorageService, Azunt.Web.Components.Pages.FilesPages.Services.AzureBlobStorageService>();

#region NoteManagement
builder.Services.AddDependencyInjectionContainerForNoteApp(connectionString, Azunt.Models.Enums.RepositoryMode.EfCore);
builder.Services.AddScoped<Azunt.NoteManagement.INoteStorageService, NoOpNoteStorageService>();
#endregion

// 최신 권장 방식: HttpClientFactory 등록
builder.Services.AddHttpClient("egress-ip", client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Azunt-EgressIp/1.0");
    client.DefaultRequestHeaders.Accept.Clear();
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/plain"));
});

#region Background Service
// appsettings.json 바인딩
builder.Services.Configure<BackgroundScreeningOptions>(
    builder.Configuration.GetSection("BackgroundScreening"));

// 정책 서비스 DI 
builder.Services.AddScoped<IBackgroundScreeningPolicy, BackgroundScreeningPolicy>();
#endregion

// 기본 연결 문자열로 모듈 등록 (Service/DbContextFactory 등)
builder.Services.AddTenantSettingsModule(builder.Configuration);

// 공통 DI 묶음
builder.Services.AddAzuntWeb(builder.Configuration);

#region Serilog
// 1. Serilog 컬럼 옵션 정의
var columnOptions = new ColumnOptions
{
    Store = new List<StandardColumn>
    {
        StandardColumn.Message,
        StandardColumn.MessageTemplate,
        StandardColumn.Level,
        StandardColumn.TimeStamp,
        StandardColumn.Exception,
        StandardColumn.Properties
    }
};

// 2. Serilog 로거 구성
Serilog.Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override(
        "Microsoft", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override(
        "Microsoft.Hosting.Lifetime",
        Serilog.Events.LogEventLevel.Information)
    .WriteTo.Console()
    .WriteTo.MSSqlServer(
        connectionString: builder.Configuration.GetConnectionString("DefaultConnection"),
        sinkOptions: new MSSqlServerSinkOptions
        {
            TableName = "AppLogs",
            AutoCreateSqlTable = true
        },
        restrictedToMinimumLevel: Serilog.Events.LogEventLevel.Error,
        columnOptions: columnOptions
    )
    .Enrich.FromLogContext()
    .CreateLogger();

// 3. ASP.NET Core 로깅 시스템에 Serilog를 등록
builder.Host.UseSerilog();
#endregion

builder.Services.AddDbContext<Azunt.Data.LogsDbContext>(opt =>
    opt.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddScoped<IPhotoLogService, InMemoryPhotoLogService>();

// ---------------------------------------------------------
// Azunt.AttachmentManagement
//
// Dapper mode is recommended for the first DotNetNote exercise
// because it does not need to share the existing application DbContext.
// ---------------------------------------------------------
builder.Services.AddDependencyInjectionContainerForAttachmentApp(
    connectionString,
    AttachmentServicesRegistrationExtensions.RepositoryMode.Dapper);

builder.Services.AddTransient<BundlesTableBuilder>();

var app = builder.Build();

// Install Bundles table before accepting requests
await using (var bundleSchemaScope = app.Services.CreateAsyncScope())
{
    var bundlesTableBuilder =
        bundleSchemaScope.ServiceProvider.GetRequiredService<BundlesTableBuilder>();

    await bundlesTableBuilder.EnsureAsync(connectionString);
}

// ---------------------------------------------------------
// Install or enhance dbo.Attachments before accepting requests
// ---------------------------------------------------------
var initializeSchema =
    app.Configuration.GetValue<bool>(
        "AttachmentManagement:InitializeSchemaOnStartup");

if (initializeSchema)
{
    await using var scope = app.Services.CreateAsyncScope();

    var attachmentsTableBuilder =
        scope.ServiceProvider
            .GetRequiredService<AttachmentsTableBuilder>();

    var ensureIndexes =
        app.Configuration.GetValue<bool>(
            "AttachmentManagement:EnsureIndexes");

    await attachmentsTableBuilder.EnsureAsync(
        connectionString,
        ensureIndexes);
}

using (var scope = app.Services.CreateScope())
{
    InstructionsTableBuilder.Run(scope.ServiceProvider, forMaster: true);
}


// -------------------------------------------------
// 2) Stripe SecretKey 전역 설정 (StripeConfiguration.ApiKey)
// -------------------------------------------------
using (var scope = app.Services.CreateScope())
{
    var stripeOptions = scope.ServiceProvider
        .GetRequiredService<IOptions<StripeSettings>>().Value;

    StripeConfiguration.ApiKey = stripeOptions.SecretKey;
}

//if (app.Environment.IsProduction())
{
    #region Create Changes table and add more columns
    var changesTableEnhancer = new ChangesTableSchemaEnhancer(connectionString);

    // 테이블 생성 및 컬럼 추가
    changesTableEnhancer.EnhanceChangesTable();
    #endregion
}

try
{
    var documentsTableEnhancer = new DocumentsTableEnhancer(connectionString);
    await documentsTableEnhancer.EnsureDocumentsTableColumnsAsync();
}
catch (Exception)
{
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// wwwroot 정적 파일(css, js, 이미지 등) 사용
app.UseStaticFiles();

// Endpoint 라우팅 활성화
app.UseRouting();

// CORS 정책 적용
app.UseCors("AllowAnyOrigin");

// 인증 처리
app.UseAuthentication();

// 권한 검사
app.UseAuthorization();

// Configure the HTTP request pipeline.
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapControllers();
app.MapStandaloneDemoEndpoints();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "Hawaso API"));
    app.MapStandaloneDevelopmentHealth();
}

app.MapBlazorHub();
app.MapFallbackToPage("/_Host");
app.MapRazorPages();

#region 데이터베이스 및 인증 스키마 초기화
var config = app.Services.GetRequiredService<IConfiguration>();
bool initializeDatabase = config.GetValue<bool>("Database:InitializeOnStartup");

if (initializeDatabase)
{
    DatabaseInitializer.Initialize(app.Services);
    try
    {
        new Hawaso.Infrastructures.Divisions.DivisionTableEnsurer(connectionString!).EnsureDivisionsTableExists();
        app.Logger.LogInformation("Divisions table ensured (master DB).");
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Divisions schema initialization failed.");
    }
}
else
{
    Console.WriteLine("Database initialization is skipped (Database:InitializeOnStartup = false)");
}
#endregion

#region CreateBuiltInUsersAndRoles and ResetAdministratorPassword
// 기본 역할 및 사용자 추가 및 관리자 암호 초기화 
using (var scope = app.Services.CreateScope())
{
    var scopedServices = scope.ServiceProvider;
    var configuration = scopedServices.GetRequiredService<IConfiguration>();

    // 내장 사용자 및 역할 생성
    await UserAndRoleInitializer.CreateBuiltInUsersAndRoles(scopedServices);

    // 관리자 계정 암호 초기화 여부 확인
    bool resetPassword = configuration.GetValue<bool>("PasswordReset:ResetAdministratorPassword");
    if (resetPassword)
    {
        await AdministratorPasswordResetHelper.ResetAdministratorPassword(scopedServices, "hawaso.com");
    }
}
#endregion

// **PageSchemaEnhancer** 인스턴스 생성
PageSchemaEnhancer pageSchemaEnhancer = new PageSchemaEnhancer(connectionString);
pageSchemaEnhancer.EnsurePagesTableExists();

//#region Partners Table 생성 및 컬럼 추가 데모
//var tenantSchemaEnhancerCreatePartnersTable = new TenantSchemaEnhancerCreatePartnersTable(Configuration.GetConnectionString("DefaultConnection"));
//tenantSchemaEnhancerCreatePartnersTable.EnhanceAllTenantDatabases();
//#endregion

#region Create ApplicantsTransfers Table
if (DateTime.Now < (new DateTime(2025, 2, 10)))
{
    var createTenantsTransfersTable = new TenantSchemaEnhancerCreateApplicantsTransfersTable(connectionString);
    createTenantsTransfersTable.CreateApplicantsTransfersTable();
}
#endregion

// Create AllowedIPRanges table in the default database
var defaultDbConnectionString =
    Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string 'DefaultConnection' is not configured.");

var defaultSchemaEnhancer =
    new All.Infrastructures.Cores.DefaultSchemaEnhancerCreateAllowedIPRangesTable(
        defaultDbConnectionString);

defaultSchemaEnhancer.EnhanceDefaultDatabase();

//using (var scope = app.Services.CreateScope())
//{
//    var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
//    string masterConnectionString = configuration.GetConnectionString("DefaultConnection");

//    var enhancer = new TenantSchemaEnhancerCreateCustomFieldTitlesTable(masterConnectionString);
//    enhancer.EnhanceAllTenantDatabases();
//}

#region Minimal API - GET /api/foo

// minimal-api-getting-started Program 파일에서 Foo 이름의 Minimal API 만들고 테스트하기: https://youtu.be/DROgDGtGdYU
app.MapGet("api/foo", () =>
{
    return new[]
    {
        new { Id = 1, Name = "Foo" },
        new { Id = 2, Name = "Bar" }
    };
});

#endregion

// 엔드포인트 등록
app.MapIsoCountriesEndpoint();

// Diagnostics 엔드포인트 매핑
app!.MapDiagnosticsEndpoints();

#region Employees 테이블 초기화/보강 및 시드
try
{
    var cfg = app.Services.GetRequiredService<IConfiguration>();
    var employeesSection = cfg.GetSection("Database:Initializers")
                              .GetChildren()
                              .FirstOrDefault(x =>
                                  string.Equals(x["Name"], "Employees", StringComparison.OrdinalIgnoreCase));

    if (employeesSection != null)
    {
        bool forMaster = bool.TryParse(employeesSection["ForMaster"], out var fm) ? fm : false;
        bool enableSeeding = bool.TryParse(employeesSection["EnableSeeding"], out var es) ? es : false;

        EmployeesTableBuilder.Run(app.Services, forMaster: forMaster, enableSeeding: enableSeeding);

        Console.WriteLine(
            $"Employees table initialization finished. Target={(forMaster ? "Master" : "Tenants")}, Seed={enableSeeding}"
        );
    }
    else
    {
        Console.WriteLine("Employees initializer not configured in Database:Initializers. Skipped.");
    }
}
catch (Exception ex)
{
    Console.WriteLine($"Employees table initialization failed: {ex.Message}");
}
#endregion

#region Employees 테이블에 LicenseNumberSort 컬럼 및 인덱스 추가
// 2026-05-31
// Azunt.EmployeeManagement NuGet package initializer.
// 기존 Employees 테이블이 있는 테넌트 DB에 LicenseNumberSort 컬럼과 인덱스를 보장합니다.
try
{
    EmployeesLicenseNumberSortBuilder.Run(
        app.Services,
        forMaster: false);

    Console.WriteLine("Employees LicenseNumberSort column and index initialization finished. Target=Tenants");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[EmployeesLicenseNumberSortBuilder] Startup failed: {ex.Message}");
}
#endregion

// Minimal APIs
app.MapAzuntMinimalApis();

#region TenantSchemaEnhancerProfilePicture
try
{
    var configuration = app.Services.GetRequiredService<IConfiguration>();
    var loggerFactory = app.Services.GetRequiredService<ILoggerFactory>();

    var masterConn = configuration.GetConnectionString("DefaultConnection")
                     ?? throw new InvalidOperationException("Missing connection string 'DefaultConnection'.");

    var typedLogger = loggerFactory.CreateLogger<TenantSchemaEnhancerProfilePicture>();
    var enhancer33 = new TenantSchemaEnhancerProfilePicture(masterConn, typedLogger);

    enhancer33.EnsureProfilePictureColumn();
}
catch (Exception ex)
{
    app.Services.GetRequiredService<ILogger<Program>>()
        .LogError(ex, "Failed to ensure AspNetUsers.ProfilePicture column at startup.");
}
#endregion

app.Run();

/// <summary>
/// 쇼핑몰(DotNetSaleCore) 관련 의존성(종속성) 주입 관련 코드만 따로 모아서 관리
/// </summary>
void AddDependencyInjectionContainerForDotNetSaleCore(IServiceCollection services, IConfiguration configuration)
{
    services.AddDbContext<DotNetSaleCoreDbContext>(options =>
        options.UseSqlServer(configuration.GetConnectionString("DefaultConnection")), ServiceLifetime.Transient);

    services.AddTransient<ICustomerRepository, CustomerRepository>();
    services.AddTransient<ICategoryRepository, CategoryRepository>();
    services.AddTransient<IProductRepositoryAsync, ProductRepositoryAsync>();

    services.AddSingleton<ILoginRepository>(
        new LoginRepository(configuration.GetConnectionString("DefaultConnection")));

    services.AddDbContext<LoginDbContext>(options =>
        options.UseSqlServer(configuration.GetConnectionString("DefaultConnection")), ServiceLifetime.Transient);

    services.AddTransient<ILoginRepositoryAsync, LoginRepositoryAsync>();
}

void EnhanceTenantDatabases(IServiceProvider services, IConfiguration configuration)
{
    var masterConnectionString = configuration.GetConnectionString("DefaultConnection");
    var schemaEnhancerApplications = new TenantSchemaEnhancerAddColumnApplications(masterConnectionString);
    schemaEnhancerApplications.EnhanceAllTenantDatabases();
}