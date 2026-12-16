using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// A state mark over an enemy's head, built separately so it never turns with their body and has no collider. It reads
/// the current state's mark; it cannot get out of step with what they are doing.
/// </summary>
internal sealed class StateMark
{
    private const float DrawHeight = 3f;
    private const float Ahead = 0.9f;
    private const int FontSize = 64;
    private const float CharacterSize = 0.15f;

    private static bool _warnedUnavailable;
    private readonly GameObject _root;
    private readonly TextMesh _text;

    public StateMark(string ownerName)
    {
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (font == null)
        {
            WarnUnavailable("the built-in LegacyRuntime.ttf font wasn't found");
            return;
        }

        Material material = font.material;
        if (material == null || material.shader == null)
        {
            WarnUnavailable("the built-in font has no usable material or shader");
            return;
        }

        _root = new GameObject($"{ownerName} state mark");
        _root.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        _text = _root.AddComponent<TextMesh>();
        _text.font = font;
        _text.fontSize = FontSize;
        _text.fontStyle = FontStyle.Bold;
        _text.characterSize = CharacterSize;
        _text.anchor = TextAnchor.MiddleCenter;
        _text.alignment = TextAlignment.Center;

        MeshRenderer renderer = _root.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        _root.SetActive(false);
    }

    /// <summary>
    /// Shows `mark` above the body, or hides the mark for null. `colour` overrides the mark's own (red "!", yellow "?"), for
    /// what the state alone can't tell: an enemy in Aggro holding a pocket, or flanking it.
    /// </summary>
    public void Show(string mark, Vector3 at, Color? colour = null)
    {
        if (_root == null) return;
        if (mark == null)
        {
            _root.SetActive(false);
            return;
        }

        if (_text.text != mark) _text.text = mark;
        Color want = colour ?? (mark == "!"
            ? new Color(1f, 0.25f, 0.2f)
            : mark == "?"
                ? new Color(1f, 0.85f, 0.2f)
                : Color.white);
        if (_text.color != want) _text.color = want;

        _root.transform.position = at + Vector3.up * DrawHeight + Vector3.forward * Ahead;
        _root.SetActive(true);
    }

    /// <summary>Destroys the mark with its enemy.</summary>
    public void Destroy()
    {
        if (_root != null) Object.Destroy(_root);
    }

    private static void WarnUnavailable(string reason)
    {
        if (_warnedUnavailable) return;
        _warnedUnavailable = true;
        Debug.LogError($"StateMark: {reason}, so enemies won't show state marks.");
    }
}
