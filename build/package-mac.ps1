# Requires PowerShell 7, Python 3.10+ and rcodesign 0.29 in cache/rcodesign.
# Publish each RID with --self-contained true -p:PublishSingleFile=true.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

# Use zipfile so a Windows build can explicitly set the Unix host and mode bits.
@'
import hashlib, json, plistlib, shutil, subprocess, sys, tempfile, zipfile
from pathlib import Path
from struct import unpack_from

root = Path(sys.argv[1]).resolve()
dist, cache = root / 'dist/1.2.2', root / 'cache'
dist.mkdir(parents=True, exist_ok=True)
signer, = (cache / 'rcodesign').glob('*/rcodesign.exe')
digests = {x['filename']: x['hash'] for x in json.loads((root / 'build/mac-assets.json').read_text('utf-8-sig'))}

def check(ok, detail):
    if not ok:
        raise RuntimeError(detail)

def verify_native(path, cpu, contents, resources):
    # rcodesign verify expects a CMS identity. For ad-hoc signatures check
    # CodeDirectory page hashes in each Mach-O slice directly instead.
    raw = memoryview(path.read_bytes())
    offsets = [0]
    if raw[:4] == b'\xca\xfe\xba\xbe':
        count, = unpack_from('>I', raw, 4)
        offsets = [unpack_from('>I', raw, 16 + i*20)[0] for i in range(count)]
    architectures = set()
    for offset in offsets:
        data = raw[offset:]
        magic, arch, _, _, count = unpack_from('<5I', data)
        check(magic == 0xfeedfacf, path)
        architectures.add(arch)
        pos = 32
        for _ in range(count):
            command, size = unpack_from('<II', data, pos)
            if command == 0x1d:  # LC_CODE_SIGNATURE
                start, length = unpack_from('<II', data, pos + 8)
                signature = data[start:start + length]
                break
            pos += size
        else:
            raise RuntimeError(f'No code signature for {path}')
        magic, _, slots = unpack_from('>III', signature)
        check(magic == 0xfade0cc0, path)
        found = False
        for i in range(slots):
            kind, index = unpack_from('>II', signature, 12 + i*8)
            if kind not in (0, 0x1000):  # primary / alternate CodeDirectory
                continue
            magic, length, _, flags, hashes, _, _, pages, limit, n, algorithm, _, shift = unpack_from('>9I4B', signature, index)
            cd = signature[index:index + length]
            digest = {1: hashlib.sha1, 2: hashlib.sha256}[algorithm]
            page = 1 << shift
            check(magic == 0xfade0c02 and flags & 2 and limit == start and pages == (limit + page - 1)//page, path)
            actual = b''.join(digest(data[j:min(j+page, limit)]).digest() for j in range(0, limit, page))
            check(actual == cd[hashes:hashes+pages*n], f'Invalid page hash in {path}')
            if path.name == 'PrismLink':
                for slot, file in [(1, 'Info.plist'), (3, '_CodeSignature/CodeResources')]:
                    check(cd[hashes-slot*n:hashes-(slot-1)*n] == digest((contents/file).read_bytes()).digest(), file)
            else:
                nested = resources['MacOS/' + path.name]
                check(digest(cd).hexdigest()[:40] in nested['requirement'], path)
            found = True
        check(found, path)
    check(cpu in architectures, f'Wrong CPU in {path}')

def package(arch, host, cpu, stage):
    app = stage / 'PrismLink.app'
    contents = app / 'Contents'
    binaries = contents / 'MacOS'
    source = root / 'build' / ('osx-' + arch)
    check((source/'PrismLink').is_file(), f'Missing executable in {source}')
    check(all(p.is_file() and (p.name in ('PrismLink','createdump') or p.suffix == '.dylib') for p in source.iterdir()),
          f'Publish into an empty directory with -p:PublishSingleFile=true and DebugType=none: {source}')
    shutil.copytree(source, binaries)
    (contents/'Resources').mkdir()
    icon = 'Resources/PrismLink.icns'
    shutil.copyfile(root/'design/PrismLink.icns', contents/icon)
    info = dict(CFBundleName='PrismLink', CFBundleExecutable='PrismLink', CFBundleIdentifier='local.prismlink.desktop',
                CFBundlePackageType='APPL', CFBundleVersion='1.2.2', CFBundleShortVersionString='1.2.2',
                CFBundleIconFile='PrismLink.icns', CFBundleInfoDictionaryVersion='6.0', NSHighResolutionCapable=True,
                LSMinimumSystemVersion='13.0', NSBonjourServices=['_nvstream._tcp'],
                NSLocalNetworkUsageDescription='连接已授权的局域网电脑，并让其他设备发现本机。',
                NSScreenCaptureUsageDescription='开启共享时，Sunshine 需要采集本机屏幕。',
                NSAudioCaptureUsageDescription='开启声音共享时，Sunshine 需要采集本机音频。',
                NSMicrophoneUsageDescription='Sunshine may share audio from the selected input. Sunshine 可使用所选音频输入进行声音共享。')
    (contents/'Info.plist').write_bytes(plistlib.dumps(info))
    subprocess.run([signer, '-C', '/dev/null', 'sign', '--timestamp-url', 'none', app], check=True)
    resources = plistlib.loads((contents/'_CodeSignature/CodeResources').read_bytes())['files2']
    check(resources[icon]['hash2'] == hashlib.sha256((contents/icon).read_bytes()).digest(), icon)
    for file in binaries.iterdir():
        verify_native(file, cpu, contents, resources)

    files = {p.relative_to(stage).as_posix(): p for p in app.rglob('*') if p.is_file()}
    for name in ['PrismViewer-1.2.2.dmg', f'Sunshine-macOS-{host}.dmg']:
        path = cache / 'mac' / name
        check(hashlib.sha256(path.read_bytes()).hexdigest() == digests[name], f'Unexpected SHA-256 for {name}')
        files[name] = path
    for name in ['Quickstart.md','使用说明.md', '第三方组件.md']:
        files[name] = root / name
    for file in (root/'licenses').glob('*.txt'):
        files['licenses/' + file.name] = file

    output = stage / f'PrismLink-macOS-{arch}.zip'
    with zipfile.ZipFile(output, 'w') as archive:
        for name, file in files.items():
            entry = zipfile.ZipInfo.from_file(file, name)
            entry.create_system = 3
            entry.external_attr = (0o100755 if file.parent == binaries else 0o100644) << 16
            entry.compress_type = zipfile.ZIP_STORED if file.suffix == '.dmg' else zipfile.ZIP_DEFLATED
            with archive.open(entry, 'w') as dest, file.open('rb') as src:
                shutil.copyfileobj(src, dest)
    with zipfile.ZipFile(output) as archive:
        check(archive.testzip() is None, output)
        for file in binaries.iterdir():
            entry = archive.getinfo(file.relative_to(stage).as_posix())
            check(entry.create_system == 3 and entry.external_attr >> 16 == 0o100755, entry.filename)
    output.replace(dist / output.name)
    print(f'{output.name} verified: native code hashes, bundle resources, DMG hashes, ZIP CRC and executable modes')

for target in [('arm64', 'arm64', 0x0100000c), ('x64', 'x86_64', 0x01000007)]:
    with tempfile.TemporaryDirectory(dir=root/'build', prefix='mac-stage-') as temp:
        stage = Path(temp).resolve()
        check(stage.parent == root/'build', stage)
        package(*target, stage)
'@ | python -I -X utf8 - $root
if ($LASTEXITCODE -ne 0) { throw "macOS packaging failed ($LASTEXITCODE)" }
