using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RnxCleaner.Core;

/// <summary>
/// Fondos de la vista previa del HUD: fotos oficiales de la tienda de Steam de varios juegos en primera persona.
/// No van dentro del programa: se bajan de Steam la primera vez que se ven y se guardan en la carpeta de datos.
/// </summary>
public static class HudScenes
{
    public sealed record Scene(string Id, string Name, string Path);

    private const string Store = "https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/";

    public static readonly Scene[] All =
    [
        new("cs2", "CS2", "730/ss_0f8cf82d019c614760fd20801f2bb4001da7ea77.1920x1080.jpg"),
        new("mirage", "CS2 (2)", "730/ss_ef98db5d5a4d877531a5567df082b0fb62d75c80.1920x1080.jpg"),
        new("rust", "Rust", "252490/ss_e825b087b95e51c3534383cfd75ad6e8038147c3.1920x1080.jpg"),
        new("cod", "Call of Duty", "3595270/2d536bd00da327ced20e890eb900d6ad6053ba42/ss_2d536bd00da327ced20e890eb900d6ad6053ba42.1920x1080.jpg"),
        new("r6", "Rainbow Six", "359550/ed7031c3a2f3f58a8db6f3c79bead8de3f1cad2f/ss_ed7031c3a2f3f58a8db6f3c79bead8de3f1cad2f.1920x1080.jpg"),
        new("pubg", "PUBG", "578080/1ab55ce84484630645bdb49b383ebaee5412391b/ss_1ab55ce84484630645bdb49b383ebaee5412391b.1920x1080.jpg"),
        new("doom", "DOOM", "782330/ss_1fcebe3689c6a941257509a2ac4b2fdfb1344730.1920x1080.jpg"),
        new("finals", "The Finals", "2073850/4c29090e4c91ae9559edd0cad0a9f612b6c57b7b/ss_4c29090e4c91ae9559edd0cad0a9f612b6c57b7b.1920x1080.jpg"),
    ];

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static string Dir => System.IO.Path.Combine(AppPaths.Root, "hud-scenes");

    /// <summary>La foto lista para pintar, o null si no se puede bajar ni leer.</summary>
    public static async Task<Brush?> LoadAsync(string id)
    {
        if (All.FirstOrDefault(x => x.Id == id) is not { } scene) return null;
        // El nombre lleva la foto: si en otra version cambia, se baja la nueva
        var file = System.IO.Path.Combine(Dir, scene.Path.Split('/')[^1]);
        try
        {
            if (!File.Exists(file))
            {
                var bytes = await Http.GetByteArrayAsync(Store + scene.Path).ConfigureAwait(false);
                Directory.CreateDirectory(Dir);
                var tmp = $"{file}.{Guid.NewGuid():N}.tmp";
                await File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false);
                File.Move(tmp, file, true);
            }
            return await Task.Run(() => Read(file)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Detail("HUD SCENE: " + ex.Message);
            // Un archivo a medias o danado no se queda guardado
            if (ex is not (HttpRequestException or TaskCanceledException)) try { File.Delete(file); } catch { }
            return null;
        }
    }

    private static Brush Read(string file)
    {
        using var s = File.OpenRead(file);
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        // Solo se ve de fondo en la vista previa: con el ancho de la pantalla basta (una 4K entera son ~33 MB de RAM)
        b.DecodePixelWidth = (int)Math.Clamp(System.Windows.SystemParameters.PrimaryScreenWidth, 1280, 2560);
        b.StreamSource = s;
        b.EndInit();
        b.Freeze();
        var brush = new ImageBrush(b) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        return brush;
    }

    /// <summary>Los dos casos mas dificiles para leer el HUD: un mapa muy claro y uno muy oscuro.</summary>
    public static Brush Plain(bool dark)
    {
        static Color C(string h) => (Color)ColorConverter.ConvertFromString(h);
        var b = new LinearGradientBrush(C(dark ? "#1B1E22" : "#F1F2EF"), C(dark ? "#060708" : "#C9C8BF"), new Point(0, 0), new Point(0.25, 1));
        b.Freeze();
        return b;
    }
}
