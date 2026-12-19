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
builder.Services.AddSingleton<WorkTimeService>();
builder.Services.AddSingleton<CsvImportService>();
builder.Services.AddSingleton<UserService>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        // 管理者以外がユーザー管理画面を開いたときは、トップへ戻す
        options.AccessDeniedPath = "/";
        options.Cookie.Name = "StaffNavi.Auth";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        // 停止したユーザー・設定から消した管理者・MFA を通っていない Cookie は、ログイン中でも次の操作で締め出す
        options.Events.OnValidatePrincipal = async context =>
        {
            var users = context.HttpContext.RequestServices.GetRequiredService<UserService>();
            // MFA を通っていない Cookie（MFA 導入前のログイン）も締め出す
            if (context.Principal == null || !context.Principal.HasClaim(UserService.AmrClaim, "mfa") || !users.IsStillValid(context.Principal))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    })
    // パスワードは合っていて、認証アプリの確認コード（MFA）を待っている間の Cookie（10分）
    .AddCookie(UserService.MfaScheme, options =>
    {
        options.Cookie.Name = "StaffNavi.Mfa";
        options.LoginPath = "/Account/Login";
        options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
        options.SlidingExpiration = false;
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
    options.Conventions.AllowAnonymousToPage("/Account/Mfa");
    options.Conventions.AllowAnonymousToPage("/Account/Forgot");
    options.Conventions.AllowAnonymousToPage("/Error");
});

var app = builder.Build();

// JSON のデータを MySQL に移す（dotnet StaffNavi.dll --migrate-json-to-mysql）。移したら終了する
if (args.Contains(StorageMigration.Command))
{
    return StorageMigration.Run(app.Services, storage, builder.Configuration.GetConnectionString("StaffNavi"), args.Contains(StorageMigration.MastersOnly));
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

// 初期パスワード・再発行したパスワードでログインした人は、パスワードを変えるまで他の画面を使えない
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? "";
    if (context.User.HasClaim(UserService.MustChangeClaim, "1")
        && !Path.HasExtension(path)
        && !path.StartsWith("/Account/Password", StringComparison.OrdinalIgnoreCase)
        && !path.StartsWith("/Account/Logout", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Redirect("/Account/Password");
        return;
    }
    await next();
});

app.MapStaticAssets();
app.MapRazorPages()
   .WithStaticAssets();

app.Run();
return 0;
