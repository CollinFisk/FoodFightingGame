using System;
using UnityEngine;

public class TickManager : MonoBehaviour
{
    public static TickManager Instance { get; private set; }
    public int CurrentTick { get; private set; }
    public static event Action<int> OnTick;
    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        Time.fixedDeltaTime = 1f / 30f;
    }

    private void FixedUpdate()
    {
        CurrentTick++;
        OnTick?.Invoke(CurrentTick);
    }
}
