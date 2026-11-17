using System.Collections.Generic;
using UnityEngine;

// 土石料粒子（混合式：地面用高度網格，挖起、倒出、掉落時才產生看得到的土塊或彩球）
//   粒子不用物理引擎，自己計算落下；落到土面時把體積加回高度網格（SoilField），手機也跑得動
//   外觀用 GPU 實例化繪製（Graphics.DrawMeshInstanced）
public class SoilParticles : MonoBehaviour
{
    public enum Style { Soil = 0, Balls = 1 }

    struct Particle
    {
        public Vector3 pos, vel;
        public Quaternion rot;
        public Vector3 scale;
        public float radius, volume, life;
        public bool resting;
        public byte style, color;
    }

    public static SoilParticles Instance { get; private set; }

    [Tooltip("同時存在的粒子上限（超過時最舊的直接融入地面）")]
    public int maxParticles = 600;
    [Tooltip("落在土石料網格以外（地面）的粒子停留秒數")]
    public float restTime = 25f;
    public float gravity = 9.81f * 2.5f;
    [Tooltip("沒有土石料網格時的地面高度")]
    public float defaultGroundY = 0f;

    static readonly Color[] BallColors =
    {
        new Color(0.95f, 0.2f, 0.2f), new Color(1f, 0.82f, 0.1f), new Color(0.15f, 0.5f, 0.95f), new Color(0.2f, 0.8f, 0.3f),
    };
    static readonly Color[] SoilColors = { new Color(0.42f, 0.29f, 0.17f), new Color(0.33f, 0.23f, 0.14f), new Color(0.5f, 0.37f, 0.23f) };

    readonly List<Particle> particles = new List<Particle>();
    int landCount;
    Mesh sphere;
    Material[] ballMats, soilMats;
    readonly List<Matrix4x4>[] batches = new List<Matrix4x4>[8];

    public static SoilParticles EnsureInstance()
    {
        if (Instance != null) return Instance;
        return new GameObject("SoilParticles").AddComponent<SoilParticles>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere = tmp.GetComponent<MeshFilter>().sharedMesh;
        Destroy(tmp);
        ballMats = MakeMats(BallColors, 0.6f);
        soilMats = MakeMats(SoilColors, 0.05f);
        for (int i = 0; i < batches.Length; i++) batches[i] = new List<Matrix4x4>();
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    static Material[] MakeMats(Color[] colors, float smooth)
    {
        // 用 Resources 裡開啟 GPU Instancing 的材質當樣板：
        // 建置時 Unity 只保留「有材質用到」的 shader 版本，純 Shader.Find 產生的材質在手機上會畫不出來
        var template = Resources.Load<Material>("YiBi/BallInstanced");
        var shader = template == null ? (Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) : null;
        var mats = new Material[colors.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            mats[i] = template != null ? new Material(template) : new Material(shader);
            mats[i].enableInstancing = true;
            mats[i].SetColor("_BaseColor", colors[i]);
            mats[i].color = colors[i];
            mats[i].SetFloat("_Smoothness", smooth);
        }
        return mats;
    }

    public Material MaterialFor(Style style, int colorIndex)
    {
        var arr = style == Style.Balls ? ballMats : soilMats;
        return arr[Mathf.Abs(colorIndex) % arr.Length];
    }

    public int ColorCount(Style style) => style == Style.Balls ? ballMats.Length : soilMats.Length;
    public Mesh SphereMesh => sphere;

    // 產生一顆粒子；volume > 0 的粒子落到土面時會把體積加回高度網格
    public void Emit(Vector3 pos, Vector3 vel, float radius, float volume, Style style)
    {
        if (particles.Count >= maxParticles) LandOldest();
        var p = new Particle
        {
            pos = pos, vel = vel, radius = radius, volume = volume,
            style = (byte)style, color = (byte)Random.Range(0, 16),
            rot = Random.rotation,
            scale = style == Style.Balls ? Vector3.one * radius * 2f
                    : new Vector3(Random.Range(1.6f, 2.4f), Random.Range(1.1f, 1.7f), Random.Range(1.6f, 2.4f)) * radius,
        };
        particles.Add(p);
    }

    void LandOldest()
    {
        if (particles.Count == 0) return;
        var p = particles[0];
        if (!p.resting && p.volume > 0f) DepositAt(p.pos, p.radius, p.volume);
        particles.RemoveAt(0);
    }

    // 粒子下方的土面
    float SurfaceBelow(Vector3 p, out SoilField field)
    {
        field = null;
        float best = float.NegativeInfinity;
        foreach (var f in SoilField.All)
        {
            if (f == null || !f.isActiveAndEnabled || !f.Contains(p)) continue;
            float s = f.SurfaceAt(p);
            if (s > best && s <= p.y + 0.5f) { best = s; field = f; }
        }
        return field != null ? best : defaultGroundY;
    }

    static void DepositAt(Vector3 p, float r, float volume)
    {
        foreach (var f in SoilField.All)
            if (f != null && f.isActiveAndEnabled && f.Contains(p)) { f.Deposit(p, Mathf.Max(r * 1.5f, f.cellSize), volume); return; }
    }

    void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        for (int i = particles.Count - 1; i >= 0; i--)
        {
            var p = particles[i];
            if (p.resting)
            {
                p.life -= dt;
                if (p.life <= 0f) { particles.RemoveAt(i); continue; }
                particles[i] = p;
                continue;
            }
            p.vel += Vector3.down * gravity * dt;
            p.pos += p.vel * dt;
            float ground = SurfaceBelow(p.pos, out var field);
            if (p.pos.y - p.radius <= ground)
            {
                if (field != null)
                {
                    // 落到土石料上：體積融入高度網格，粒子消失
                    if (p.volume > 0f) field.Deposit(p.pos, Mathf.Max(p.radius * 1.5f, field.cellSize), p.volume);
                    if (p.style == (byte)Style.Soil && p.volume > 0f && (++landCount % 5) == 0) SoilDust.Puff(p.pos, 2, false);
                    particles.RemoveAt(i);
                    continue;
                }
                if (p.volume <= 0f) { particles.RemoveAt(i); continue; }
                // 落在一般地面：停留一段時間（看得到撒落的土石）
                p.pos.y = ground + p.radius * 0.8f;
                p.resting = true;
                p.life = restTime;
                p.vel = Vector3.zero;
            }
            particles[i] = p;
        }
    }

    void Update()
    {
        if (particles.Count == 0) return;
        foreach (var b in batches) b.Clear();
        foreach (var p in particles)
        {
            int key = p.style * 4 + (p.color % ColorCount((Style)p.style));
            batches[key].Add(Matrix4x4.TRS(p.pos, p.rot, p.scale));
        }
        for (int k = 0; k < batches.Length; k++)
        {
            if (batches[k].Count == 0) continue;
            var mat = MaterialFor((Style)(k / 4), k % 4);
            DrawBatch(sphere, mat, batches[k]);
        }
    }

    // 一次最多 1023 個實例
    public static void DrawBatch(Mesh mesh, Material mat, List<Matrix4x4> list)
    {
        for (int start = 0; start < list.Count; start += 1023)
        {
            int n = Mathf.Min(1023, list.Count - start);
            if (start == 0 && n == list.Count) Graphics.DrawMeshInstanced(mesh, 0, mat, list);
            else Graphics.DrawMeshInstanced(mesh, 0, mat, list.GetRange(start, n));
        }
    }
}
