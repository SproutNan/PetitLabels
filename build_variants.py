"""Build the two Windows outputs without editing the original MaaPetit folder.
Run using CPython 3.12 (the bundled interpreter works). Fetching missing plant icons requires network access at build time.
"""
import argparse
from pathlib import Path
import hashlib
import json
import os
import shutil
import subprocess

HERE=Path(__file__).resolve().parent
INTEGRATION=HERE/'integration'
PACK='living-icons-80642a1c.npz'
CSC=Path(os.environ.get('WINDIR',r'C:\Windows'))/'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
RUNTIME=('python.exe','python3.dll','python312.dll','python312.zip','python312._pth',
         'vcruntime140.dll','vcruntime140_1.dll','LICENSE.txt','_ctypes.pyd','libffi-8.dll',
         '_decimal.pyd','_bz2.pyd','_lzma.pyd','unicodedata.pyd','_socket.pyd','select.pyd',
         'pyexpat.pyd','_wmi.pyd','_uuid.pyd','_multiprocessing.pyd','_queue.pyd')
REQUIRED_DATA=('cuisine_ingredient_icons.npz','cuisine_dish_icons.npz','material_prices.json','flower_inventory.npz','flower_ui.npz')
OCR_FILES={'maafw/onnxruntime_maa.dll','resource/model/ocr/rec.onnx','resource/model/ocr/keys.txt',
           'licenses/MaaCommonAssets-MIT.txt','licenses/PaddleOCR-Apache-2.0.txt'}
OCR_FILES.update('python/Lib/site-packages/maapetit/'+name for name in (
    '__init__.py','agent/__init__.py','agent/img_types.py','agent/model_metrics.py','agent/ort_ctypes.py'))
TEXT={
    "zh_cn":("物品名浮窗","建设和背包显示物品名与花色，岛建按 Ctrl+F 高亮查找。自动记忆本机数量，格连商店只显示已记录物品。Windows 专用，可在托盘清空记录。"),
    "en_us":("Item name overlay","Show labels and flower colors in construction and backpack views. Ctrl+F highlights visible construction items. Remembers counts locally for shop hints. Clear records from the tray. Windows only."),
}
BUILD_HOOK='''
def stage_item_labels(output: Path) -> None:
    """Compile the Windows label overlay and verify its upstream icon bundle."""
    folder = output / "item-labels"
    folder.mkdir(exist_ok=True)
    src = ROOT / "scripts/item_labels"
    csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    subprocess.run([
        str(csc), "/nologo", "/codepage:65001", "/target:winexe", "/platform:x64",
        "/optimize+", "/unsafe", "/define:HOSTED", "/r:System.Drawing.dll", "/r:System.Windows.Forms.dll",
        "/out:" + str(folder / "ItemLabels.exe"), str(src / "Labels.cs"),
    ], check=True)
    shutil.copy2(src / "recognizer.py", folder)
    shutil.copy2(src / "collection_view.py", folder)
    manifest = read_json(ROOT / "build/resource-packs/living-icons.json")
    name = manifest["url"].rsplit("/", 1)[1]
    if name != "living-icons-80642a1c.npz":
        raise ValueError("Check the item overlay against the new icon format and digest")
    pack = download({"name": name, "url": manifest["url"], "sha256": manifest["sha256"]})
    shutil.copy2(pack, folder / name)
    # Prepare the optional tree atlas once at build time, never from a game session.
    try:
        subprocess.run([
            str(output / "python/python.exe"), "-B", "-I", "-X", "utf8",
            str(src / "prepare_plants.py"), str(CACHE / "item-plants"), str(folder / "plants.npz"),
        ], check=True, timeout=120)
    except (subprocess.CalledProcessError, subprocess.TimeoutExpired):
        print("Tree atlas unavailable. Other labels are still enabled.", flush=True)


'''


def add_before(path, key, text):
    old = path.read_bytes()
    pattern = key.encode()
    if old.count(pattern)!=1:
        raise RuntimeError(f"Unexpected layout in {path}: {key}")
    path.write_bytes(old.replace(pattern,text.encode()+pattern,1))


def install_task(target, source=False):
    agent=target/('src/maapetit/agent' if source else 'python/Lib/site-packages/maapetit/agent')
    add_before(target/'interface.json','    "tasks/TreeChopping.json",','    "tasks/ItemLabels.json",\n')
    add_before(agent/'main.py','import maapetit.agent.action.island_map',
               'import maapetit.agent.action.item_labels\n')
    shutil.copy2(INTEGRATION/'item_labels.py',agent/'action/item_labels.py')
    shutil.copy2(INTEGRATION/'ItemLabels.json',target/'tasks')
    shutil.copy2(INTEGRATION/'item_labels.json',target/'resource/pipeline')
    for lang,(name,desc) in TEXT.items():
        pair=f'  "task.item_labels.label": "{name}",\n  "task.item_labels.description": "{desc}",\n'
        add_before(target/f'resource/i18n/{lang}.json','  "setting.game_engine.label":',pair)
    if source:
        (target/'tests').mkdir(exist_ok=True)
        shutil.copy2(INTEGRATION/'test_item_labels.py',target/'tests/test_item_labels.py')
        tools=target/'scripts/item_labels'
        tools.mkdir(exist_ok=True)
        for name in ('Labels.cs','recognizer.py','collection_view.py','test_scroll.py','test_collection.py','prepare_plants.py'):
            shutil.copy2(HERE/name,tools)
        add_before(target/'scripts/release.py','def copy_runtime_assets(output: Path)',BUILD_HOOK)
        add_before(target/'scripts/release.py','    copy_runtime_assets(output)\n','    stage_item_labels(output)\n')
        (target/'changelog.d/item-labels.feat.md').write_text(
            '- Windows 实验性任务新增物品名浮窗，在建设和背包中标注物品与花色，支持岛建 Ctrl+F 查找与格连商店的已拥有数量提示。\n',encoding='utf8')


def selected(rel):
    prefix='python/Lib/site-packages/'
    if rel in OCR_FILES:
        return True
    if rel in {'python/'+f for f in RUNTIME} or rel in {'resource/data/'+f for f in REQUIRED_DATA}:
        return True
    if not rel.startswith(prefix):
        return False
    tail=Path(rel[len(prefix):])
    if tail.parts[0] not in ('cv2','numpy','numpy.libs'):
        return False
    if set(tail.parts)&{'__pycache__','tests','testing_data','f2py','doc','examples'}:
        return False
    if tail.name.startswith('opencv_videoio_ffmpeg'):
        return False
    return tail.suffix.lower() in {'.py','.pyd','.dll','.txt','.json'}


def build(src,target,portable):
    if not (src/'MaaPetit.exe').is_file() or not (src/'integrity-manifest.json').is_file():
        raise ValueError('Choose a complete MaaPetit portable installation.')
    if target==src or target.is_relative_to(src) or src.is_relative_to(target) or target==HERE:
        raise ValueError('Use a separate output directory.')
    manifest=json.loads((src/'integrity-manifest.json').read_text('utf8'))
    files={**manifest['tier1'],**manifest['tier2']}
    # A whitelist prevents copying preferences, caches, logs or account data.
    for rel,info in files.items():
        if portable and not selected(rel):
            continue
        start=(src/rel).resolve()
        end=(target/rel).resolve()
        if not start.is_relative_to(src) or not end.is_relative_to(target):
            raise ValueError(rel)
        if Path(rel).parts[0].lower() in {'config','logs','debug','cache','exports','screenshots'}:
            raise ValueError(rel)
        if hashlib.sha256(start.read_bytes()).hexdigest()!=info['sha256']:
            raise ValueError('Unexpected input file '+rel)
        end.parent.mkdir(parents=True,exist_ok=True)
        shutil.copy2(start,end)
    if portable:
        work=target
        shutil.copy2(HERE/'LICENSE',work)
        shutil.copy2(HERE/'NumPy-LICENSE.txt',work)
        exe='物品名浮窗.exe'
        shutil.copy2(HERE/'resource/PetitLabels.ico',work/'resource')
        for name in ('ONNXRuntime-LICENSE','ONNXRuntime-ThirdPartyNotices.txt'):
            shutil.copy2(HERE/name,work/'licenses')
        for name in ('Labels.cs','test_scroll.py','test_collection.py','test_seeds.py','test_buds.py','Breeding.cs','FAQ.txt','build_portable.cmd'):
            shutil.copy2(HERE/name,work)
        for atlas in ('seeds','crops'):
            file=atlas+'.npz'
            if (HERE/file).is_file():
                shutil.copy2(HERE/file,work)
            else:
                subprocess.run([str(src/'python/python.exe'),'-B','-I','-X','utf8',str(HERE/'prepare_plants.py'),
                                str(HERE/'.build'/atlas),str(work/file),'--'+atlas],check=True,timeout=240)
    else:
        for name in ('integrity-manifest.json','integrity-manifest.sig'):
            shutil.copy2(src/name,target)
        install_task(target)
        work=target/'item-labels'
        work.mkdir(exist_ok=True)
        exe='ItemLabels.exe'
        shutil.copy2(HERE/'Labels.cs',work)
    if (HERE/'plants.npz').is_file():
        shutil.copy2(HERE/'plants.npz',work)
    else:
        subprocess.run([str(src/'python/python.exe'),'-B','-I','-X','utf8',str(HERE/'prepare_plants.py'),
                        str(HERE/'.build/plants'),str(work/'plants.npz')],check=True,timeout=120)
    for name in ('recognizer.py','collection_view.py',PACK):
        shutil.copy2(HERE/name,work)
    if portable:
        subprocess.run([str(work/'python/python.exe'),'-B','-I','-X','utf8',
                        str(work/'recognizer.py'),'--prepare-index'],check=True)
    subprocess.run([str(CSC),'/nologo','/codepage:65001','/target:winexe','/platform:x64',
                    '/optimize+','/unsafe','/define:'+('PORTABLE' if portable else 'HOSTED'),
                    '/out:'+str(work/exe),'/r:System.Drawing.dll','/r:System.Windows.Forms.dll',
                    *(['/win32icon:'+str(work/'resource/PetitLabels.ico'),str(work/'Breeding.cs')] if portable else []),
                    str(work/'Labels.cs')],check=True)
    print('Built',work/exe)


if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('flavor',choices=['portable','hosted'])
    p.add_argument('maapetit',type=Path)
    p.add_argument('output',type=Path)
    args=p.parse_args()
    if args.output.exists() and any(args.output.iterdir()):
        raise ValueError('Please choose an empty directory')
    build(args.maapetit.resolve(),args.output.resolve(),args.flavor=='portable')
