using UnityEngine;

// 挖土、卸土時揚起的塵土（Unity 內建 ParticleSystem，執行時建立，不需要額外素材）
//   材質優先使用 Resources/YiBi/SoilDust（確保手機版有包含粒子 Shader），沒有時才用程式建立
public class SoilDust : MonoBehaviour
{
    static SoilDust instance;
    ParticleSystem ps;
    float lastPuff;

    public static void Puff(Vector3 pos, int count, bool big)
    {
        if (instance == null) instance = new GameObject("SoilDust").AddComponent<SoilDust>();
        instance.Emit(pos, count, big);
    }

    void Awake()
    {
        ps = gameObject.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 400;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 1.2f);
        main.gravityModifier = -0.03f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        var emission = ps.emission; emission.enabled = false;
        var shape = ps.shape; shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = 0.5f;
        var sol = ps.sizeOverLifetime; sol.enabled = true; sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.5f, 1f, 1.6f));
        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.55f, 0.15f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var vel = ps.limitVelocityOverLifetime; vel.enabled = true; vel.dampen = 0.15f; vel.limit = 0.5f;
        var r = GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.material = LoadMaterial();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    static Material LoadMaterial()
    {
        var m = Resources.Load<Material>("YiBi/SoilDust");
        if (m != null) return m;
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit");
        m = new Material(shader);
        m.SetFloat("_Surface", 1f);
        m.SetFloat("_Blend", 0f);
        m.SetOverrideTag("RenderType", "Transparent");
        m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetInt("_ZWrite", 0);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.renderQueue = 3000;
        m.SetTexture("_BaseMap", SoftCircle());
        m.mainTexture = m.GetTexture("_BaseMap");
        return m;
    }

    // 柔邊圓形貼圖（塵土的形狀）
    public static Texture2D SoftCircle()
    {
        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();
        return tex;
    }

    void Emit(Vector3 pos, int count, bool big)
    {
        // 同一時間太多揚塵就略過，避免手機負擔
        if (!big && Time.time - lastPuff < 0.08f) return;
        lastPuff = Time.time;
        var ep = new ParticleSystem.EmitParams
        {
            position = pos,
            applyShapeToPosition = true,
            startColor = new Color(0.55f, 0.45f, 0.33f, 1f),
            startSize = big ? Random.Range(2.5f, 4f) : Random.Range(1.2f, 2.2f),
        };
        ps.Emit(ep, count);
    }
}
