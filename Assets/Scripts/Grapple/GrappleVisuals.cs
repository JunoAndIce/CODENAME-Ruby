using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// What the grapple draws: the orb on the marked node and the chain. Built in code, so it needs no asset or Inspector wiring, and
/// it has no collider, so it never eats a ray, a bullet or the rope.
/// </summary>
internal sealed class GrappleVisuals
{
    private readonly GameObject _orb;
    private readonly LineRenderer _chain;
    private readonly Material _material;

    public GrappleVisuals(float orbSize)
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            Debug.LogError("GrappleVisuals: the Sprites/Default shader wasn't found, so the grapple draws with Unity's missing-material pink.");
        else
            _material = new Material(shader) { color = Color.white };   // unlit

        _orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        _orb.name = "Grapple Aim Orb";
        Object.DestroyImmediate(_orb.GetComponent<Collider>());
        _orb.transform.localScale = Vector3.one * orbSize;
        var renderer = _orb.GetComponent<MeshRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        if (_material != null) renderer.sharedMaterial = _material;
        _orb.SetActive(false);

        _chain = new GameObject("Grapple Chain").AddComponent<LineRenderer>();
        _chain.widthMultiplier = 0.08f;
        _chain.startColor = _chain.endColor = new Color(0.25f, 0.25f, 0.25f);
        _chain.shadowCastingMode = ShadowCastingMode.Off;
        _chain.receiveShadows = false;
        if (_material != null) _chain.sharedMaterial = _material;
        _chain.enabled = false;
    }

    public void DrawChain(Vector3[] points, int count)
    {
        _chain.enabled = true;
        _chain.positionCount = count;
        _chain.SetPositions(points);
    }

    public void HideChain()
    {
        if (_chain != null) _chain.enabled = false;
    }

    public void ShowOrb(Vector3 at)
    {
        _orb.SetActive(true);
        _orb.transform.position = at;
    }

    public void HideOrb()
    {
        // Leaving Play destroys objects in no fixed order, so the orb can be gone before the grapple hides it.
        if (_orb != null) _orb.SetActive(false);
    }

    public void Dispose()
    {
        if (_orb != null) Object.Destroy(_orb);
        if (_chain != null) Object.Destroy(_chain.gameObject);
        if (_material != null) Object.Destroy(_material);
    }
}
