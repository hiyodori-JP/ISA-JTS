using UnityEngine;

/// <summary>プール(Pool)の、出した物の時間を見て、しまう係。Pool が自動で作る(シーンに置かなくてよい)</summary>
public class PoolRunner : MonoBehaviour
{
    void Update()
    {
        Pool.Tick();
    }
}
