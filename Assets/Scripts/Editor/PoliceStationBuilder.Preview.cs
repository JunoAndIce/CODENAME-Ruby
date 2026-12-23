using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Level previews: pictures of a built level, saved to the project's Logs folder (gitignored, outside Assets so
/// nothing imports them), for checking a build by eye without entering Play. Two shots, both through the scene's own
/// camera so they carry its post-processing (tonemapping, bloom, vignette) as the Game view does:
///   {name}-overview.png  the whole floor from straight above;
///   {name}-ruby.png      what the game camera shows at Ruby's start, at its own zoom.
/// The camera is moved and resized for each shot and put back exactly, so the scene is left as it was.
/// </summary>
public static partial class PoliceStationBuilder
{
    private const int PreviewWidth = 1600;

    [MenuItem("Tools/Ruby/Save Level Preview")]
    private static void SavePreviewMenu()
    {
        Scene scene = SceneManager.GetActiveScene();
        SavePreviews(string.IsNullOrEmpty(scene.name) ? "Level" : scene.name);
    }

    private static void SavePreviews(string name)
    {
        Camera cam = Camera.main;
        if (cam == null)
        {
            Camera[] cameras = Object.FindObjectsByType<Camera>();
            cam = cameras.Length > 0 ? cameras[0] : null;
        }
        if (cam == null)
        {
            Debug.LogWarning("Level preview: the scene has no camera, so no preview was saved.");
            return;
        }

        Bounds? floor = null;
        foreach (Renderer renderer in Object.FindObjectsByType<Renderer>())
            if (renderer.gameObject.name == "Floor") floor = floor is Bounds b ? Encapsulated(b, renderer.bounds) : renderer.bounds;
        PlayerController[] players = Object.FindObjectsByType<PlayerController>();
        PlayerController player = players.Length > 0 ? players[0] : null;

        string folder = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs");
        Directory.CreateDirectory(folder);

        Transform t = cam.transform;
        Vector3 position = t.position;
        bool orthographic = cam.orthographic;
        float size = cam.orthographicSize;
        RenderTexture target = cam.targetTexture;
        try
        {
            cam.orthographic = true;
            if (floor is Bounds area)
            {
                // Straight down, the whole floor in frame.
                int height = Mathf.RoundToInt(PreviewWidth * area.size.z / Mathf.Max(area.size.x, 0.01f));
                cam.orthographicSize = Mathf.Max(area.size.z, area.size.x * height / PreviewWidth) / 2f;
                Aim(cam, area.center);
                Shoot(cam, PreviewWidth, height, Path.Combine(folder, $"{name}-overview.png"));
            }
            if (player != null)
            {
                cam.orthographicSize = size;
                Aim(cam, player.transform.position);
                Shoot(cam, PreviewWidth, PreviewWidth * 9 / 16, Path.Combine(folder, $"{name}-ruby.png"));
            }
        }
        finally
        {
            t.position = position;
            cam.orthographic = orthographic;
            cam.orthographicSize = size;
            cam.targetTexture = target;
            cam.ResetAspect();
        }
        Debug.Log($"Level preview: saved Logs/{name}-overview.png and Logs/{name}-ruby.png.");
    }

    private static Bounds Encapsulated(Bounds a, Bounds b)
    {
        a.Encapsulate(b);
        return a;
    }

    /// <summary>Slides the camera, keeping its height and turn, so its view's centre lands on `point` on the floor.</summary>
    private static void Aim(Camera cam, Vector3 point)
    {
        Transform t = cam.transform;
        Vector3 forward = t.forward;
        // Where the view's centre meets the floor's plane now; a camera looking level is just moved over the point.
        Vector3 centre = forward.y < -0.01f ? t.position + forward * ((point.y - t.position.y) / forward.y) : t.position;
        t.position += new Vector3(point.x - centre.x, 0f, point.z - centre.z);
    }

    private static void Shoot(Camera cam, int width, int height, string path)
    {
        RenderTexture rt = new(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        RenderTexture previous = RenderTexture.active;
        cam.targetTexture = rt;
        cam.aspect = (float)width / height;
        cam.Render();
        RenderTexture.active = rt;
        Texture2D image = new(width, height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        image.Apply();
        RenderTexture.active = previous;
        cam.targetTexture = null;
        File.WriteAllBytes(path, image.EncodeToPNG());
        Object.DestroyImmediate(image);
        rt.Release();
        Object.DestroyImmediate(rt);
    }
}
