using KingdomIdle.Balance;
using UnityEngine;

namespace KingdomIdle.MageTower
{
    [CreateAssetMenu(menuName = "KingdomIdle/MageTower/Growth")]
    public sealed class MageTowerGrowthSO : ScriptableObject
    {
        public MageGrowthRates rates = MageGrowthRates.Default;
    }
}
