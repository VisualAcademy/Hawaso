using Microsoft.AspNetCore.StaticFiles;

namespace Hawaso.Apis;

[Route("api/[controller]")]
[ApiController]
public class ImageConversionController(IWebHostEnvironment environment) : ControllerBase
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    [HttpGet("{fileName}")]
    public async Task<IActionResult> GetBase64Image(string fileName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName)
            || fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains(':')
            || fileName is "." or "..")
            return BadRequest("Invalid image file name.");

        if (!ContentTypes.TryGetContentType(fileName, out var contentType)
            || contentType is not ("image/png" or "image/jpeg" or "image/gif" or "image/webp" or "image/bmp" or "image/x-icon"))
            return BadRequest("Unsupported image type.");

        var directory = new DirectoryInfo(Path.Combine(environment.WebRootPath, "images", "logos"));
        if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            return NotFound("이미지를 찾을 수 없습니다.");
        var file = new FileInfo(Path.Combine(directory.FullName, fileName));
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            return NotFound("이미지를 찾을 수 없습니다.");
        if (file.Length > 5 * 1024 * 1024)
            return BadRequest("Image exceeds 5 MB.");

        var bytes = await System.IO.File.ReadAllBytesAsync(file.FullName, cancellationToken);
        return Ok($"data:{contentType};base64,{Convert.ToBase64String(bytes)}");
    }
}
