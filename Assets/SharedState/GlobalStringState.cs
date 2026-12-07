using UnityEngine;

namespace SharedState;

[CreateAssetMenu(menuName = "Shared State/Global String")]
public class GlobalStringState : GlobalState<string>, IStringState { }
