using UnityEngine;

namespace SharedState;

[CreateAssetMenu(menuName = "Shared State/Global Vector2")]
public class GlobalVector2State : GlobalState<Vector2>, IVector2State { }
