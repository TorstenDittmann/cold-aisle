# How the models in models/ were made

Each line of `tools/models.txt` is `name|prompt`. Every model was generated with Meshy
(text to 3D: a preview at about 4,000 triangles, then a base-colour texture), using the
Meshy CLI with the key in the `MESHY_API_KEY` environment variable. The key is never stored
in this repository.

    meshy text-to-3d create --mode preview --prompt "<prompt>" --target-formats glb \
        --data '{"should_remesh":true,"target_polycount":4000,"topology":"triangle"}'
    meshy text-to-3d create --mode refine --preview-task-id <id> --enable-pbr false --texture-resolution 2k

Each download was then made small for the web build with glTF Transform:

    python3 tools/model_texture.py   # shrinks the texture to 256 or 512, ignoring unused texels so no dark seams appear
    gltf-transform weld out.glb out.glb
    gltf-transform simplify out.glb out.glb --ratio 0.4 --error 0.03   # small props only
    gltf-transform prune out.glb out.glb

`office_chair` came out as two chairs; one was cut away by hand. `security_camera` was
generated and not used. Heights, facing and stretch for each model are set in
`scripts/build.gd` (`MODEL_H`, `MODEL_TURN`, `MODEL_STRETCH`). `sign_fire.png` is drawn by hand.

Three models were repaired by `tools/fix_models.py` after they were made: `pallet_truck` had a
second handle standing up off the fork tips, `waste_bin` had no bottom, and `lockers` came out as
a slab a tenth as deep as it should be (the body is deepened; the doors keep their shape).

To look at every model as the game builds it (top row) beside the model as made (bottom row):

    xvfb-run -a godot --rendering-driver opengl3 --path . -s tools/model_sheet.gd -- --out=/tmp/sheets
    godot --headless --path . -s tools/model_audit.gd    # triangle, normal, hole and UV-stretch counts
