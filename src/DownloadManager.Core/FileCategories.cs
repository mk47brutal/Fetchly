namespace DownloadManager.Core;

/// <summary>Sorts file names into a handful of categories by extension (used for folders and the list filter).</summary>
public static class FileCategories
{
    public const string Video = "Video";
    public const string Music = "Music";
    public const string Images = "Images";
    public const string Documents = "Documents";
    public const string Archives = "Archives";
    public const string Programs = "Programs";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> All =
        [Video, Music, Images, Documents, Archives, Programs, Other];

    private static readonly Dictionary<string, string> ByExtension = Build();

    private static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string category, string extensions)
        {
            foreach (var e in extensions.Split(' ', StringSplitOptions.RemoveEmptyEntries)) map["." + e] = category;
        }
        Add(Video, "mp4 mkv avi mov wmv flv webm m4v mpg mpeg 3gp ts");
        Add(Music, "mp3 wav flac aac ogg m4a opus wma mid");
        Add(Images, "jpg jpeg png gif webp bmp svg tif tiff ico heic avif");
        Add(Documents, "pdf doc docx xls xlsx ppt pptx txt rtf epub mobi csv odt ods odp md");
        Add(Archives, "zip rar 7z tar gz tgz bz2 xz iso img cab");
        Add(Programs, "exe msi apk deb rpm dmg appx msix bat cmd ps1 jar");
        return map;
    }

    public static string ForFileName(string? fileName)
    {
        var ext = Path.GetExtension(fileName ?? "");
        return ext.Length > 0 && ByExtension.TryGetValue(ext, out var category) ? category : Other;
    }
}
