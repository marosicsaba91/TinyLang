using UnityEngine;

namespace SharedState;

[CreateAssetMenu(menuName = "Shared State/Global Color")]
public class GlobalColorState : GlobalState<Color>, IColorState { }
