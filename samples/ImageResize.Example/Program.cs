using ImageResize.AspNetCore.Extensions;
using ImageResize.Codecs.Magick;

var builder = WebApplication.CreateBuilder(args);

// Binds environment defaults + appsettings.json "ImageResize" section cleanly.
builder.AddImageResize();
builder.Services.AddImageResizeMagickCodec();
builder.Services.AddRazorPages();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// Register before routing and static assets so resize URLs are intercepted.
app.UseImageResize();

app.UseRouting();
app.UseAuthorization();
app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();

app.Run();
