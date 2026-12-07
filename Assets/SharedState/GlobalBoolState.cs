using UnityEngine;

namespace SharedState;

[CreateAssetMenu(menuName = "Shared State/Global Bool")]
public class GlobalBoolState : GlobalState<bool>, IBoolState { }
