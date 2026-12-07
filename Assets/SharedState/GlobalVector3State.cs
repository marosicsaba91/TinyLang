using UnityEngine;

namespace SharedState;

[CreateAssetMenu(menuName = "Shared State/Global Vector3")]
public class GlobalVector3State : GlobalState<Vector3>, IVector3State { }
