using UnityEngine;

namespace SharedState;

[CreateAssetMenu(menuName = "Shared State/Global Float")]
public class GlobalFloatState : GlobalState<float>, IFloatState { }
