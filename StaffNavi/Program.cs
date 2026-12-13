using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.WebEncoders;
using Microsoft.Extensions.Options;
using StaffNavi.Services;

// CSV（Shift_JIS）の読み書き用
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.Configure<DemoOptions>(builder.Configuration.GetSection("Demo"));
// 保存先（Storage:Provider）：Json＝App_Data の JSON ファイル（デモ）／MySql＝MariaDB・MySQL（接続文字列 ConnectionStrings:StaffNavi）
var storage = builder.Configuration.GetSection("Storage").Get<StorageOptions>() ?? new StorageOptions();
builder.Services.AddSingleton(storage);
builder.Services.AddSingleton<DataStore>();
if (storage.IsMySql)
{
    builder.Services.AddSingleton<LaborRepository>(_ => new MySqlLaborRepository(builder.Configuration.GetConnectionString("StaffNavi") ?? ""));
}
else
{
    builder.Services.AddSingleton<LaborRepository, JsonLaborRepository>();
}
builder.Services.AddSingleton<LaborService>();
builder.Services.AddSingleton<CsvImportService>();
builder.Services.AddSingleton<AdvanceService>();
builder.Services.AddSingleton<DemoSeeder>();
builder.Services.AddSingleton<UserService>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        // 管理者以外がユーザー管理画面を開いたときは、トップへ戻す
        options.AccessDeniedPath = "/";
        options.Cookie.Name = "StaffNavi.Demo";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        // 停止したユーザー・設定から消した管理者は、ログイン中でも次の操作で締め出す
        options.Events.OnValidatePrincipal = async context =>
        {
            var users = context.HttpContext.RequestServices.GetRequiredService<UserService>();
            if (context.Principal == null || !users.IsStillValid(context.Principal))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    })
    // スタッフ用アプリ（前払い申請）のログイン。管理画面とは別のCookieにする
    .AddCookie(StaffNavi.Pages.App.AppPageModel.Scheme, options =>
    {
        options.LoginPath = "/App/Login";
        options.Cookie.Name = "StaffNavi.App";
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = true;
    });
// ユーザー管理画面は、設定ファイル（Demo:Users）に書いた管理者だけが使える
builder.Services.AddAuthorization(options =>
    options.AddPolicy(UserService.AdminPolicy, policy => policy.RequireClaim(UserService.AdminClaim, "1")));
// 日本語をHTML文字参照に変換せずそのまま出力する
builder.Services.Configure<WebEncoderOptions>(options => options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AuthorizeFolder("/Users", UserService.AdminPolicy);
    options.Conventions.AllowAnonymousToPage("/Account/Login");
    options.Conventions.AllowAnonymousToPage("/Error");
    // スタッフ用アプリは管理画面のログインを使わず、AppPageModel でスタッフのログインを確認する
    options.Conventions.AllowAnonymousToFolder("/App");
});

var app = builder.Build();

// JSON のデータを MySQL に移す（dotnet StaffNavi.dll --migrate-json-to-mysql）。移したら終了する
if (args.Contains(StorageMigration.Command))
{
    return StorageMigration.Run(app.Services, storage, builder.Configuration.GetConnectionString("StaffNavi"), args.Contains(StorageMigration.MastersOnly));
}

app.Services.GetRequiredService<DemoSeeder>().EnsureSeeded();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

// 公開期限を過ぎたデモ環境は、すべての画面を公開終了表示にする
app.Use(async (context, next) =>
{
    var expiresAt = context.RequestServices.GetRequiredService<IOptionsMonitor<DemoOptions>>().CurrentValue.ExpiresAt;
    var path = context.Request.Path;
    var isAsset = path.StartsWithSegments("/css") || path.StartsWithSegments("/lib") || path.StartsWithSegments("/favicon.ico");
    if (expiresAt != null && Clock.Now > expiresAt && !isAsset)
    {
        context.Response.StatusCode = StatusCodes.Status410Gone;
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(
            "<!DOCTYPE html><html lang=\"ja\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
            "<title>公開終了</title><link rel=\"stylesheet\" href=\"/css/site.css\"></head><body class=\"auth-body\">" +
            "<div class=\"auth-card text-center\"><h1 class=\"h5 mb-3\">デモ環境の公開は終了しました</h1>" +
            "<p class=\"text-muted mb-0\">本デモ環境はお打ち合わせでのご確認用として一時的に公開していたものです。<br>ご確認いただき、ありがとうございました。</p>" +
            "</div></body></html>");
        return;
    }
    await next();
});

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
return 0;
