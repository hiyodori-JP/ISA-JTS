using UnityEngine;

/// <summary>シーンの歩兵(FpsPlayer)を、航空機に乗れるようにする</summary>
static class FpsBoarding
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Attach()
    {
        foreach (FpsPlayer player in Object.FindObjectsByType<FpsPlayer>(FindObjectsSortMode.None))
            if (player.GetComponent<ISA.Air.FcBoarder>() == null) player.gameObject.AddComponent<ISA.Air.FcBoarder>();
    }
}
