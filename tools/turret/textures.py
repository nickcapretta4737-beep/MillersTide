"""Run with Python and Pillow before export.py, passing the original turret zip."""
from pathlib import Path
from sys import argv
from zipfile import ZipFile
from PIL import Image, ImageOps

out = Path(__file__).resolve().parents[2] / 'Mod/GameData/Worlds/MillerTide/Turret'
out.mkdir(parents=True, exist_ok=True)

with ZipFile(argv[1]) as archive:
    def read(suffix, size):
        with archive.open('textures/Material.001_' + suffix) as file:
            return Image.open(file).resize((size, size), Image.Resampling.LANCZOS)

    read('albedo.jpg', 2048).save(out / 'Albedo.jpg', quality=93, subsampling=0, optimize=True)
    read('normal.png', 1536).save(out / 'Normal.png', optimize=True)
    # Standard metallic workflow reads metallic in R, occlusion in G and
    # smoothness in A. The runtime shares this linear texture between two slots.
    metallic = read('metallic.jpg', 1024)
    ao = read('AO.jpg', 1024)
    smooth = ImageOps.invert(read('roughness.jpg', 1024))
    Image.merge('RGBA', (metallic, ao, Image.new('L', ao.size), smooth)).save(out / 'Metallic.png', optimize=True)
