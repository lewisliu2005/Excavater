using UnityEngine;

// 土石料高度網格：可以被挖斗挖走、也可以堆上土石料
//   本物件的位置為網格左下角（本地 X、Z 為網格方向），高度以本物件的 Y 為 0
//   diggable = false 時只能堆放（例如卡車料斗），挖斗碰到土面會停住
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class SoilField : MonoBehaviour
{
    [Tooltip("網格大小（本地 X、Z）")]
    public Vector2 size = new Vector2(10f, 10f);
    public float cellSize = 0.2f;
    [Tooltip("可以挖掘")]
    public bool diggable = true;
    [Tooltip("最低可挖到的高度（相對本物件）")]
    public float floorHeight = -5f;
    // 依位置決定最低可挖高度（本地 x、z → 相對本物件的高度）；設定後取代 floorHeight
    //   例如第四站：只有溝渠範圍可以挖到地面以下，其餘地底就像一道看不見的牆
    public System.Func<Vector2, float> floorAt;
    public float FloorAtLocal(Vector2 local) => floorAt != null ? floorAt(local) : floorHeight;
    [Tooltip("更新網格外觀的最短間隔（秒）")]
    public float meshUpdateInterval = 0.06f;
    [Tooltip("沒有土石料時隱藏（例如空的卡車料斗）")]
    public bool hideWhenEmpty = false;
    [Tooltip("外觀：Soil＝土面網格；Balls＝球池（表面畫成一顆顆彩球）")]
    public SoilParticles.Style look = SoilParticles.Style.Soil;
    [Tooltip("球池的球半徑")]
    public float ballRadius = 0.3f;

    // 場景中所有土石料網格（粒子落地時用來找土面）
    public static readonly System.Collections.Generic.List<SoilField> All = new System.Collections.Generic.List<SoilField>();
    void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    void OnDisable() { All.Remove(this); }

    int nx, nz;
    float[] h;
    Mesh mesh;
    Vector3[] verts;
    bool dirty;
    float lastMeshUpdate;

    public int CountX => nx;
    public int CountZ => nz;
    public float CellArea => cellSize * cellSize;

    void Awake() { EnsureInit(); }

    public void EnsureInit()
    {
        // AddComponent 時 Awake 會先用預設尺寸初始化；之後改了 size／cellSize 要重新建立網格
        int wantX = Mathf.Max(2, Mathf.RoundToInt(size.x / cellSize));
        int wantZ = Mathf.Max(2, Mathf.RoundToInt(size.y / cellSize));
        if (h != null && nx == wantX && nz == wantZ) return;
        nx = wantX;
        nz = wantZ;
        h = new float[nx * nz];
        BuildMesh();
    }

    // 以函式設定初始高度（x、z 為本地座標）
    public void SetHeights(System.Func<float, float, float> f)
    {
        EnsureInit();
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
                h[j * nx + i] = f((i + 0.5f) * cellSize, (j + 0.5f) * cellSize);
        dirty = true;
        UpdateMesh();
    }

    public float GetCell(int i, int j) => h[Mathf.Clamp(j, 0, nz - 1) * nx + Mathf.Clamp(i, 0, nx - 1)];
    public Vector2 CellCenterLocal(int i, int j) => new Vector2((i + 0.5f) * cellSize, (j + 0.5f) * cellSize);

    public bool LocalToCell(Vector2 local, out int i, out int j)
    {
        i = Mathf.FloorToInt(local.x / cellSize);
        j = Mathf.FloorToInt(local.y / cellSize);
        return i >= 0 && j >= 0 && i < nx && j < nz;
    }

    public Vector2 ToLocal(Vector3 world)
    {
        Vector3 p = transform.InverseTransformPoint(world);
        return new Vector2(p.x, p.z);
    }

    public bool Contains(Vector3 world)
    {
        Vector2 l = ToLocal(world);
        return l.x >= 0f && l.y >= 0f && l.x < nx * cellSize && l.y < nz * cellSize;
    }

    // 土面高度（世界 Y）
    public float SurfaceAt(Vector3 world)
    {
        EnsureInit();
        LocalToCell(ToLocal(world), out int i, out int j);
        return transform.position.y + GetCell(i, j);
    }

    // 挖斗不可穿過的高度：土石料本身擋不住挖斗（挖斗裝滿時會把土推開），只有底部（地基、料斗底板）會擋住
    public float HardSurfaceAt(Vector3 world, bool canDig)
    {
        return transform.position.y + (diggable ? FloorAtLocal(ToLocal(world)) : 0f);
    }

    // 挖掘：bottomAt(世界 x, z) 回傳挖斗在該處的最低點（世界 Y，沒有則回傳 null），回傳挖走的體積
    public float Carve(System.Func<float, float, float?> bottomAt, Bounds worldBounds, float maxVolume)
    {
        if (!diggable || maxVolume <= 0f) return 0f;
        EnsureInit();
        GetCellRange(worldBounds, out int i0, out int i1, out int j0, out int j1);
        float baseY = transform.position.y;
        float removed = 0f;
        for (int j = j0; j <= j1 && removed < maxVolume; j++)
            for (int i = i0; i <= i1 && removed < maxVolume; i++)
            {
                Vector2 c = CellCenterLocal(i, j);
                Vector3 w = transform.TransformPoint(new Vector3(c.x, 0f, c.y));
                float? b = bottomAt(w.x, w.z);
                if (!b.HasValue) continue;
                float bottom = Mathf.Max(b.Value - baseY, FloorAtLocal(c));
                int k = j * nx + i;
                if (h[k] <= bottom) continue;
                float dv = (h[k] - bottom) * CellArea;
                if (removed + dv > maxVolume)
                {
                    float part = (maxVolume - removed) / CellArea;
                    h[k] -= part;
                    removed = maxVolume;
                }
                else
                {
                    h[k] = bottom;
                    removed += dv;
                }
                dirty = true;
            }
        return removed;
    }

    // 堆放土石料：以 worldCenter 為中心、radius 範圍平均堆高（不超出網格的部分回傳）
    public float Deposit(Vector3 worldCenter, float radius, float volume)
    {
        EnsureInit();
        Vector2 c = ToLocal(worldCenter);
        int r = Mathf.Max(1, Mathf.CeilToInt(radius / cellSize));
        LocalToCell(c, out int ci, out int cj);
        int count = 0;
        for (int j = cj - r; j <= cj + r; j++)
            for (int i = ci - r; i <= ci + r; i++)
                if (i >= 0 && j >= 0 && i < nx && j < nz && (CellCenterLocal(i, j) - c).sqrMagnitude <= radius * radius) count++;
        if (count == 0) return volume;
        float dh = volume / (count * CellArea);
        for (int j = cj - r; j <= cj + r; j++)
            for (int i = ci - r; i <= ci + r; i++)
                if (i >= 0 && j >= 0 && i < nx && j < nz && (CellCenterLocal(i, j) - c).sqrMagnitude <= radius * radius)
                    h[j * nx + i] += dh;
        Relax(ci, cj, r + 2);
        dirty = true;
        return 0f;
    }

    // 讓堆起來的土石料自然崩落（坡度太陡時往旁邊流）
    void Relax(int ci, int cj, int r)
    {
        float maxStep = cellSize * 1.2f; // 約 50 度的安息角
        for (int iter = 0; iter < 4; iter++)
            for (int j = Mathf.Max(0, cj - r); j <= Mathf.Min(nz - 1, cj + r); j++)
                for (int i = Mathf.Max(0, ci - r); i <= Mathf.Min(nx - 1, ci + r); i++)
                {
                    int k = j * nx + i;
                    for (int d = 0; d < 4; d++)
                    {
                        int ni = i + (d == 0 ? 1 : d == 1 ? -1 : 0), nj = j + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        if (ni < 0 || nj < 0 || ni >= nx || nj >= nz) continue;
                        int nk = nj * nx + ni;
                        float diff = h[k] - h[nk];
                        if (diff > maxStep)
                        {
                            float move = (diff - maxStep) * 0.25f;
                            h[k] -= move; h[nk] += move;
                        }
                    }
                }
    }

    void GetCellRange(Bounds wb, out int i0, out int i1, out int j0, out int j1)
    {
        // 世界外框的 4 個角轉成本地格子範圍
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity, minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
        for (int k = 0; k < 4; k++)
        {
            Vector3 p = new Vector3((k & 1) == 0 ? wb.min.x : wb.max.x, 0f, (k & 2) == 0 ? wb.min.z : wb.max.z);
            Vector2 l = ToLocal(p);
            minX = Mathf.Min(minX, l.x); maxX = Mathf.Max(maxX, l.x);
            minZ = Mathf.Min(minZ, l.y); maxZ = Mathf.Max(maxZ, l.y);
        }
        i0 = Mathf.Clamp(Mathf.FloorToInt(minX / cellSize), 0, nx - 1);
        i1 = Mathf.Clamp(Mathf.FloorToInt(maxX / cellSize), 0, nx - 1);
        j0 = Mathf.Clamp(Mathf.FloorToInt(minZ / cellSize), 0, nz - 1);
        j1 = Mathf.Clamp(Mathf.FloorToInt(maxZ / cellSize), 0, nz - 1);
        if (maxX < 0f || maxZ < 0f || minX > nx * cellSize || minZ > nz * cellSize) { i1 = i0 - 1; j1 = j0 - 1; }
    }

    // 指定本地矩形內的土石料體積（高度大於 0 的部分）與平均高度
    public float VolumeAbove(Rect localRect, float level = 0f)
    {
        float v = 0f;
        ForCells(localRect, (i, j, k) => { if (h[k] > level) v += (h[k] - level) * CellArea; });
        return v;
    }

    // 指定本地矩形內，與目標高度的最大偏差
    public float MaxDeviation(Rect localRect, float level, out float worstHigh, out float worstLow)
    {
        float hi = float.NegativeInfinity, lo = float.PositiveInfinity;
        ForCells(localRect, (i, j, k) => { hi = Mathf.Max(hi, h[k]); lo = Mathf.Min(lo, h[k]); });
        worstHigh = hi - level; worstLow = lo - level;
        return Mathf.Max(Mathf.Abs(worstHigh), Mathf.Abs(worstLow));
    }

    public void ForCells(Rect localRect, System.Action<int, int, int> visit)
    {
        EnsureInit();
        int i0 = Mathf.Clamp(Mathf.FloorToInt(localRect.xMin / cellSize), 0, nx - 1), i1 = Mathf.Clamp(Mathf.CeilToInt(localRect.xMax / cellSize) - 1, 0, nx - 1);
        int j0 = Mathf.Clamp(Mathf.FloorToInt(localRect.yMin / cellSize), 0, nz - 1), j1 = Mathf.Clamp(Mathf.CeilToInt(localRect.yMax / cellSize) - 1, 0, nz - 1);
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
            {
                Vector2 c = CellCenterLocal(i, j);
                if (localRect.Contains(c)) visit(i, j, j * nx + i);
            }
    }

    // ===== 外觀 =====
    void BuildMesh()
    {
        mesh = new Mesh { name = "Soil" };
        mesh.indexFormat = (nx + 1) * (nz + 1) > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.MarkDynamic();
        verts = new Vector3[(nx + 1) * (nz + 1)];
        var uv = new Vector2[verts.Length];
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
            {
                verts[j * (nx + 1) + i] = new Vector3(i * cellSize, 0f, j * cellSize);
                uv[j * (nx + 1) + i] = new Vector2(i * cellSize * 0.5f, j * cellSize * 0.5f);
            }
        var tris = new int[nx * nz * 6];
        int t = 0;
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, d = c + 1;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }
        mesh.vertices = verts;
        mesh.uv = uv;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        GetComponent<MeshFilter>().sharedMesh = mesh;
    }

    void LateUpdate()
    {
        if (dirty && Time.unscaledTime - lastMeshUpdate >= meshUpdateInterval) UpdateMesh();
    }

    void Update()
    {
        if (look == SoilParticles.Style.Balls) DrawBalls();
    }

    // ===== 球池外觀：在土面上排一層彩球（往下再一層，從側面看有厚度） =====
    readonly System.Collections.Generic.List<Matrix4x4>[] ballBatches = new System.Collections.Generic.List<Matrix4x4>[4];
    bool ballsDirty = true;

    void DrawBalls()
    {
        var sp = SoilParticles.EnsureInstance();
        if (ballsDirty)
        {
            ballsDirty = false;
            for (int c = 0; c < 4; c++) { if (ballBatches[c] == null) ballBatches[c] = new System.Collections.Generic.List<Matrix4x4>(); ballBatches[c].Clear(); }
            float step = ballRadius * 1.9f;
            Vector3 sc = Vector3.one * ballRadius * 2f;
            int row = 0;
            for (float z = ballRadius; z < nz * cellSize - ballRadius * 0.5f; z += step * 0.87f, row++)
                for (float x = ballRadius + (row % 2) * step * 0.5f; x < nx * cellSize - ballRadius * 0.5f; x += step)
                {
                    LocalToCell(new Vector2(x, z), out int i, out int j);
                    float top = GetCell(i, j);
                    if (top < ballRadius * 0.5f) continue;
                    for (int layer = 0; layer < 2; layer++)
                    {
                        float y = top - ballRadius * (0.35f + layer * 1.6f);
                        if (y < ballRadius * 0.6f) break;
                        float ox = layer == 1 ? step * 0.5f : 0f;
                        Vector3 w = transform.TransformPoint(new Vector3(x + ox, y, z + ox * 0.5f));
                        int c = (int)((Mathf.Abs(x * 7.13f + z * 3.71f + layer * 1.7f) * 10f)) % 4;
                        ballBatches[c].Add(Matrix4x4.TRS(w, Quaternion.identity, sc));
                    }
                }
        }
        for (int c = 0; c < 4; c++)
            if (ballBatches[c] != null && ballBatches[c].Count > 0)
                SoilParticles.DrawBatch(sp.SphereMesh, sp.MaterialFor(SoilParticles.Style.Balls, c), ballBatches[c]);
    }

    void UpdateMesh()
    {
        ballsDirty = true;
        if (mesh == null) return;
        lastMeshUpdate = Time.unscaledTime;
        dirty = false;
        // 頂點高度取周圍格子的平均（邊緣接地）
        for (int j = 0; j <= nz; j++)
            for (int i = 0; i <= nx; i++)
            {
                float sum = 0f; int n = 0;
                for (int dj = -1; dj <= 0; dj++)
                    for (int di = -1; di <= 0; di++)
                    {
                        int ci = i + di, cj = j + dj;
                        if (ci < 0 || cj < 0 || ci >= nx || cj >= nz) continue;
                        sum += h[cj * nx + ci]; n++;
                    }
                bool edge = i == 0 || j == 0 || i == nx || j == nz;
                verts[j * (nx + 1) + i].y = edge && diggable ? 0f : (n > 0 ? sum / n : 0f);
            }
        mesh.vertices = verts;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        if (hideWhenEmpty)
        {
            bool any = false;
            foreach (var v in h) if (v > 0.01f) { any = true; break; }
            GetComponent<MeshRenderer>().enabled = any;
        }
    }
}
