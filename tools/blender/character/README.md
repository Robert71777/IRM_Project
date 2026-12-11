# Hiker NPC character build (Blender 5.2, headless)

Deterministic scripts that build `Assets/SplintItDemo/Art/NPC/HikerCharacter.fbx` and
`Assets/SplintItDemo/Art/NPC/Hiker/HikerCharacter_{BaseColor,Normal,AO}.png`.

The output is one skinned mesh on the Mixamo armature of `Character.fbx`, reused bone for bone, with
4 materials (`NPC_Skin`, `NPC_Cloth_Top`, `NPC_Cloth_Bottom`, `NPC_Hair_Boots`) and 14 shape keys:

- `Basis`
- Expressions and breathing: `Pain`, `Relief`, `Blink`, `BreathIn`
- Lip sync: `JawOpen` and `Viseme_A` … `Viseme_H` (Rhubarb A–H mouth shapes; X = rest = all zero)

## Parts

| Part | Source |
|---|---|
| Clothed body (jacket with rolled right sleeve, trousers, boots) | Procedural SDF sculpt: `hiker_design.py`, `sdf_core.py` |
| Head, neck, hands, bare right forearm, eyes, tongue | MPFB 2 / MakeHuman base human (`mpfb_stage.py`), fitted to the Mixamo rig (`mpfb_parts.py`) |
| Hair | SDF shell grown from the fitted MPFB scalp, with clump/strand detail baked to normals (`build_mpfb.py`) |
| Teeth | Stylised dental arches fitted to the MPFB teeth |
| Mouth bag | Simple inner shell |
| Brows and lashes | Baked into the atlas from the MPFB alpha cards; no alpha geometry is shipped |
| Face shapes | MakeHuman face rig (jaw, eyelids, tongue) plus procedural lip/cheek/brow fields (`hiker_faces.py`) |

## Third-party downloads (NOT vendored in this repo)

| What | Version | Source | Licence |
|---|---|---|---|
| MPFB 2 add-on | 2.0.18 (tag v2.0.18) | https://github.com/makehumancommunity/mpfb2 (source zip `mpfb2-2.0.18.zip`, 45,601,989 bytes), also on https://extensions.blender.org/add-ons/mpfb/ | Code GPL-3.0-or-later; generated content CC0 |
| MakeHuman system assets | `makehuman_system_assets_cc0.zip` (280,737,770 bytes) | https://files2.makehumancommunity.org/asset_packs/makehuman_system_assets/makehuman_system_assets_cc0.zip | CC0 |

The shipped FBX and textures contain only CC0 MakeHuman-derived content. That covers the base-mesh
shape, the skin/eye/brow/lash texture detail baked into our own atlas, and our own procedural work.

## Setup (once)

1. Unzip `mpfb2-2.0.18.zip` and copy its `src/mpfb` folder to `<EXT>/user_default/mpfb`.
   `<EXT>` is any private folder, e.g. a temp dir.
2. Unzip the system assets and copy `eyes`, `eyebrows`, `eyelashes`, `teeth`, `tongue`, `skins`,
   `hair` and `proxymeshes` into `<EXT>/.user/user_default/mpfb/data/`.
3. Run the MPFB stage with MPFB loaded per process. It is not installed into `%APPDATA%`:

```
set BLENDER_USER_EXTENSIONS=<EXT>
set BLENDER_USER_RESOURCES=<some scratch dir>
blender --background --factory-startup --python tools/blender/character/mpfb_stage.py -- --out <CACHE>/mpfb_base.blend
```

## Build

```
blender --background --factory-startup --python tools/blender/character/build_hiker.py -- ^
    --stage full --mpfb <CACHE>/mpfb_base.blend --cache <CACHE> --previews <PREVIEW_DIR>
```

- Outputs are written to `<CACHE>/staging/` first. They are then copied into `Assets/` under the
  shared Unity lock folder (`HIKER_UNITY_LOCK` env var; an `owner.txt` with name + timestamp is
  written and the folder is removed afterwards).
- `--no-publish` builds and verifies without touching `Assets/`.
- `--resume` reuses the baked cache `.blend` and redoes shape keys, export and previews.
- Without `--mpfb`, the older all-SDF character is built.

Previews include:
- Full body, face front/3-4/profile, a 1 m VR-distance shot.
- Pain/Relief/Blink, a viseme contact sheet, and the Seated pose test.

`hiker_verify.json` is written to the preview folder. It re-imports the exported FBX and compares
every bone (name, parent, head/tail, orientation) with `Character.fbx`.

`compare_sheet.py` builds a side-by-side sheet against local reference photos. Those photos are
reference only and are never part of the project.

## Determinism

- No randomness without fixed seeds.
- MPFB macros and targets are fixed in `mpfb_stage.py` (gender 0.78, age 0.5, muscle/weight 0.5,
  proportions 0.65, mixed ethnicity).
