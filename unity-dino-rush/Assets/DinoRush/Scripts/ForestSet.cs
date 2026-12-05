// The models used for the forest (menu "DinoRush > 4. 숲 모델 넣기").
// Saved as Assets/DinoRush/Resources/DinoRushForest.asset so it survives "Build Scene".
// Empty lists fall back to the simple built-in plants.
using System.Collections.Generic;
using UnityEngine;

namespace DinoRush
{
    [CreateAssetMenu(menuName = "DinoRush/Forest Set", fileName = "DinoRushForest")]
    public class ForestSet : ScriptableObject
    {
        [Tooltip("큰 나무 (침엽수, 활엽수, 아라우카리아 등) - 약 17m로 맞춰져요")] public List<GameObject> bigTrees = new List<GameObject>();
        [Tooltip("야자수, 소철, 나무고사리 - 약 9m")] public List<GameObject> palms = new List<GameObject>();
        [Tooltip("덤불 - 약 2.2m")] public List<GameObject> bushes = new List<GameObject>();
        [Tooltip("풀, 고사리, 작은 식물 - 약 0.8m, 트랙 가까이")] public List<GameObject> groundPlants = new List<GameObject>();
        [Tooltip("바위 - 약 1.6m")] public List<GameObject> rocks = new List<GameObject>();
        [Range(0.2f, 2f), Tooltip("숲 빽빽함 (1 = 기본)")] public float density = 1f;
        [Range(0f, 2f), Tooltip("바람 세기 (0 = 안 흔들림)")] public float wind = 1f;
        [Tooltip("크기 배율 (모델이 너무 크거나 작게 느껴지면)")] public float sizeScale = 1f;
    }
}
