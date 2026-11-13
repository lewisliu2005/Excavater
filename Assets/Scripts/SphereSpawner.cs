using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class SpherePoolSpawner : MonoBehaviour
{
    // 在 Inspector 中分配球體預製件
    public GameObject spherePrefab;

    // 在 Inspector 中分配物件池的父物件
    public GameObject spherePoolParent;

    // 生成的球體數量（例如 100 個以上）
    public int sphereCount = 100;

    // 池子初始大小（建議大於或等於 sphereCount）
    public int poolSize = 150;

    // 固定座標（例如從高度 5 開始）
    public Vector3 fixedPosition = new Vector3(0f, 5f, 0f);

    // 隨機偏移範圍（增加以減少重疊，避免擠開）
    public float offsetRange = 2f;

    // 是否啟用物理（Rigidbody）？如果啟用，會逐步生成以避免初始擠開
    public bool usePhysics = false;

    // 物件池
    private List<GameObject> spherePool = new List<GameObject>();

    void Start()
    {
        // 檢查必要參數
        if (spherePrefab == null)
        {
            Debug.LogError("Sphere Prefab 未分配！請在 Inspector 中拖放 SpherePrefab。");
            return;
        }

        if (spherePoolParent == null)
        {
            Debug.LogError("Sphere Pool Parent 未分配！請在 Inspector 中拖放 SpherePool GameObject。");
            return;
        }

        // 初始化物件池
        InitializePool();

        // 檢查物件池是否成功初始化
        if (spherePool == null || spherePool.Count == 0)
        {
            Debug.LogError("物件池初始化失敗，spherePool 為空！");
            return;
        }

        // 生成球體
        if (usePhysics)
        {
            StartCoroutine(SpawnSpheresGradually());
        }
        else
        {
            SpawnSpheres();
        }
    }

    // 初始化物件池
    private void InitializePool()
    {
        // 確保 spherePool 已初始化
        if (spherePool == null)
        {
            spherePool = new List<GameObject>();
        }

        for (int i = 0; i < poolSize; i++)
        {
            if (spherePrefab == null)
            {
                Debug.LogError("無法初始化物件池：spherePrefab 為 null！");
                return;
            }

            GameObject sphere = Instantiate(spherePrefab, Vector3.zero, Quaternion.identity);
            if (sphere == null)
            {
                Debug.LogError($"無法實例化第 {i} 個球體預製件！");
                continue;
            }

            // 設為 spherePoolParent 的子物件
            sphere.transform.SetParent(spherePoolParent.transform);
            sphere.SetActive(false); // 初始停用

            // 如果啟用物理，確保有 Rigidbody 並設置為 kinematic
            if (usePhysics)
            {
                Rigidbody rb = sphere.GetComponent<Rigidbody>();
                if (rb == null)
                {
                    rb = sphere.AddComponent<Rigidbody>();
                }
                rb.isKinematic = true; // 避免初始物理互動
            }

            spherePool.Add(sphere);
        }

        Debug.Log($"物件池初始化完成，包含 {spherePool.Count} 個球體，父物件為 {spherePoolParent.name}。");
    }

    // 從池中取出球體並放置
    private void SpawnSpheres()
    {
        if (spherePool == null || spherePool.Count == 0)
        {
            Debug.LogError("無法生成球體：物件池為空！");
            return;
        }

        for (int i = 0; i < sphereCount; i++)
        {
            GameObject sphere = GetPooledSphere();
            if (sphere != null)
            {
                // 計算隨機偏移
                Vector3 randomOffset = new Vector3(
                    Random.Range(-offsetRange, offsetRange),
                    Random.Range(-offsetRange, offsetRange),
                    Random.Range(-offsetRange, offsetRange)
                );

                // 設置位置並激活
                sphere.transform.position = fixedPosition + randomOffset;
                sphere.SetActive(true);

                if (usePhysics)
                {
                    Rigidbody rb = sphere.GetComponent<Rigidbody>();
                    if (rb != null)
                    {
                        rb.isKinematic = false; // 啟用物理
                    }
                }
            }
            else
            {
                Debug.LogWarning($"無法從物件池獲取第 {i+1} 個球體，可能池子已用盡！");
            }
        }
    }

    // 逐步生成協程（用於物理模式，避免初始擠開）
    private IEnumerator SpawnSpheresGradually()
    {
        if (spherePool == null || spherePool.Count == 0)
        {
            Debug.LogError("無法生成球體：物件池為空！");
            yield break;
        }

        for (int i = 0; i < sphereCount; i++)
        {
            GameObject sphere = GetPooledSphere();
            if (sphere != null)
            {
                // 計算隨機偏移，沿 Y 軸抬高以減少碰撞
                Vector3 randomOffset = new Vector3(
                    Random.Range(-offsetRange, offsetRange),
                    Random.Range(0f, offsetRange * 2f), // 沿 Y 軸抬高
                    Random.Range(-offsetRange, offsetRange)
                );

                sphere.transform.position = fixedPosition + randomOffset;
                sphere.SetActive(true);

                if (usePhysics)
                {
                    Rigidbody rb = sphere.GetComponent<Rigidbody>();
                    if (rb != null)
                    {
                        rb.isKinematic = false; // 啟用物理
                    }
                }

                yield return new WaitForSeconds(0.001f); // 每 0.1 秒生成一個
            }
            else
            {
                Debug.LogWarning($"無法從物件池獲取第 {i+1} 個球體，可能池子已用盡！");
            }
        }
    }

    // 從池中取出可用物件
    private GameObject GetPooledSphere()
    {
        if (spherePool == null)
        {
            Debug.LogError("spherePool 為 null，無法獲取物件！");
            return null;
        }

        foreach (GameObject sphere in spherePool)
        {
            if (sphere != null && !sphere.activeInHierarchy)
            {
                return sphere;
            }
        }

        // 如果池子不夠，動態擴充
        Debug.LogWarning("物件池不足，動態擴充一個球體。");
        if (spherePrefab == null)
        {
            Debug.LogError("無法擴充物件池：spherePrefab 為 null！");
            return null;
        }

        GameObject newSphere = Instantiate(spherePrefab, Vector3.zero, Quaternion.identity);
        if (newSphere != null)
        {
            newSphere.transform.SetParent(spherePoolParent.transform);
            newSphere.SetActive(false);
            if (usePhysics)
            {
                Rigidbody rb = newSphere.GetComponent<Rigidbody>();
                if (rb == null)
                {
                    rb = newSphere.AddComponent<Rigidbody>();
                }
                rb.isKinematic = true;
            }
            spherePool.Add(newSphere);
            return newSphere;
        }

        Debug.LogError("無法實例化新球體！");
        return null;
    }
}