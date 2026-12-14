public interface IDamageable
{
    /// <summary>被弾。値は傷の重さ(5.56mm の胴体 = 1。弾薬のレベル AmmoLevel で決まる)</summary>
    void TakeDamage(float severity);
}