using UnityEngine;

namespace SharedState;

[CreateAssetMenu(menuName = "Shared State/Global Int")]
public class GlobalIntState : GlobalState<int>, IIntState { }
