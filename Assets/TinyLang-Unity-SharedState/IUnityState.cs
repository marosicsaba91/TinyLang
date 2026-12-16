using UnityEngine;

namespace SharedState;

// The Unity types' state interfaces, next to IBool, IInt, IFloat and IString of Tiny.SharedState.
public interface IVector2 : IStateSettable<Vector2> { }
public interface IVector3 : IStateSettable<Vector3> { }
public interface IColor : IStateSettable<Color> { }
