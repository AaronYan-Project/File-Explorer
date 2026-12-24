using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.IIS;
using TestProject.Filters;
using TestProject.Options;
using TestProject.Services;

namespace TestProject {
    public class Program {
        public static void Main(string[] args) {
            var builder = WebApplication.CreateBuilder(args);

            builder.Services.Configure<FileBrowserOptions>(builder.Configuration.GetSection(FileBrowserOptions.SectionName));

            var configured = builder.Configuration.GetSection(FileBrowserOptions.SectionName).Get<FileBrowserOptions>() ?? new FileBrowserOptions();
            var maxUpload = configured.MaxUploadBytes > 0 ? configured.MaxUploadBytes : 52_428_800;

            builder.Services.Configure<FormOptions>(options => {
                options.MultipartBodyLengthLimit = maxUpload;
            });
            builder.Services.Configure<IISServerOptions>(options => {
                options.MaxRequestBodySize = maxUpload;
            });
            builder.WebHost.ConfigureKestrel(options => {
                options.Limits.MaxRequestBodySize = maxUpload;
            });

            builder.Services.AddControllers(options => {
                options.Filters.Add<FileBrowserExceptionFilter>();
            });
            builder.Services.AddSingleton<FileBrowserService>();

            var app = builder.Build();

            var browser = app.Services.GetRequiredService<FileBrowserService>();
            app.Logger.LogInformation("File browser home: {Root}", browser.RootFullPath);

            if (app.Environment.IsDevelopment())
                app.UseDeveloperExceptionPage();

            app.Use(async (context, next) => {
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                await next();
            });

            app.UseHttpsRedirection();
            app.UseDefaultFiles();
            app.UseStaticFiles();
            app.MapControllers();
            app.MapFallback(async context => {
                if (context.Request.Path.StartsWithSegments("/api")) {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    await context.Response.WriteAsJsonAsync(new { error = "Not found." });
                    return;
                }

                context.Response.ContentType = "text/html; charset=utf-8";
                var index = Path.Combine(app.Environment.WebRootPath, "index.html");
                await context.Response.SendFileAsync(index);
            });

            app.Run();
        }
    }
}
