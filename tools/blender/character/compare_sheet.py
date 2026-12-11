"""Comparison sheet: reference portraits (top) vs. hiker renders (below).

blender --background --factory-startup --python compare_sheet.py -- <refs_dir> <prev_dir> <out.png>
Reference photos are NOT part of the project (downloaded separately, reference only).
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import montage
argv = sys.argv[sys.argv.index("--") + 1:]
R, P, OUT = argv[0], argv[1], argv[2]
ref = lambda n, b: (os.path.join(R, n), b)
pv = lambda n: (os.path.join(P, n), None)
rows = [
    [ref("ref_03.jpg", (0.15, 0.14, 0.82, 0.64)), ref("ref_07.jpg", (0.18, 0.12, 0.72, 0.60)),
     ref("ref_09.jpg", (0.28, 0.33, 0.68, 0.68)), ref("ref_08.jpg", (0.25, 0.08, 0.75, 0.55)),
     ref("ref_06.jpg", (0.10, 0.15, 0.80, 0.75))],
    [pv("final_face_front.png"), pv("final_face.png"), pv("final_key_Relief.png"), pv("final_face_profile.png"),
     pv("final_vr_1m.png")],
    [pv("final_key_Pain.png"), pv("final_key_Blink.png"), pv("vis_front_Viseme_D.png"), pv("vis_front_Viseme_F.png"),
     pv("vis_front_Pain_Viseme_D.png")],
]
montage.sheet(rows, OUT, cell=(330, 330))
print("SHEET", OUT)
