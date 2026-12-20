# Godot contribution ideas

Small documentation or API improvements suggested by this port (Godot 4.8 .NET):

1. **Add a complete C# runtime-navigation baking example.** Show `NavigationMeshSourceGeometryData3D`, `NavigationServer3D.ParseSourceGeometryData`, `BakeFromSourceGeometryData`, and assigning the baked mesh to a `NavigationRegion3D`. In particular, make it easy to discover that `AddProjectedObstruction` belongs to the source geometry data, not `NavigationMesh`, and that the obstruction is added after parsing but before baking.
2. **Document navigation voxel quantization next to the C# properties.** With `CellSize = 0.25`, an `AgentRadius = 0.4` is ceiled to 0.5 and emits a warning with a long C# backtrace. The property docs should state the effective quantization for agent radius, height, and climb, ideally with a short example showing how to choose compatible values.
3. **Cross-link navigation-map and navigation-mesh cell settings.** A runtime-created mesh can match the default map's cell height while still differing in cell size. A single C# example covering both region and map settings would prevent subtle path-following and edge-connection issues.
4. **Put the deferred-physics rule in the C# `Area3D.BodyEntered` example.** Setting `Monitoring` directly in the callback produces `Function blocked during in/out signal`; `SetDeferred(Area3D.PropertyName.Monitoring, false)` works. This deserves a prominent note anywhere signals demonstrate disabling or removing areas.
5. **Add an imported-skeleton posing recipe for C#.** A small example using `Skeleton3D.FindBone` and `SetBonePoseRotation` to adjust a model without animations would make the bone-local rotation convention much easier to understand.
