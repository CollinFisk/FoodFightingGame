using UnityEngine;

public interface IDamageable
{
    void ReceiveHit(int damage, Vector2 knockback, int hitstunTicks);
}