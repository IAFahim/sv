# 0544 Export silently omits a binding to the selected world in another loaded scene

Status: closed

Reproduce at 262d28e in EditMode with ABindingInAnotherSceneCannotSilentlyDisappear in ColumnsJsonExportTests and SvJsonExportTests. Move the player into a second preview scene while retaining the original world reference. Export the original world into an empty directory. Rebind the player to another world as a control.

At fd0a662 both exporters enumerated only the original scene. With two entities each published a one-entity roster. 268e69f checks the world reference on authoring objects in other loaded scenes before writing. Each exporter reports the offending object by name. The check runs only for the scene action.

Managed reproduction on the editor source with stand-ins for scene objects: both emitted one row before the fix. Afterward each named the external object and left the directory empty, then exported the one local entity when the other entity belonged to a different world. This covers an in-memory binding across loaded scenes. The manager owns the Unity EditMode run.
