"""Import one pinned official Windows Expert Bundle, only after GnuPG validation.

No Tor process is launched by this build-time script. The embedded file inventory
becomes the runtime trust root; adjacent writable checksums are not trusted.
"""
import argparse
import hashlib
import json
import pathlib
import re
import subprocess
import tarfile
import tempfile

PIN = 'EF6E286DDA85EA2A4BA7DE684E2C6E8793298290'


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--source', type=pathlib.Path, required=True)
    parser.add_argument('--gpg', type=pathlib.Path, required=True)
    parser.add_argument('--git-msys', action='store_true')
    parser.add_argument('--bundle-version', required=True)
    parser.add_argument('--tor-version', required=True)
    parser.add_argument("--component-target", type=pathlib.Path, help="New standalone component input; does not change embedded pins")
    args = parser.parse_args()
    repo = pathlib.Path(__file__).resolve().parents[2]
    archive = args.source / f'tor-expert-bundle-windows-x86_64-{args.bundle_version}.tar.gz'
    key = args.source / 'tor-browser-developers.asc'
    target = args.component_target.resolve() if args.component_target else repo / 'bin' / 'tor'
    if target.exists():
        raise RuntimeError('Tor import destination exists; never overwrite a reviewed package.')

    def argument(path):
        value = str(path.resolve())
        if args.git_msys:
            value = '/' + value[0].lower() + value[2:].replace('\\', '/')
        return value

    with tempfile.TemporaryDirectory(prefix='NetCat-Tor-Keyring-') as folder:
        options = [str(args.gpg), '--batch', '--no-autostart', '--homedir', argument(pathlib.Path(folder))]
        imported = subprocess.run(options + ['--import', argument(key)], capture_output=True)
        if imported.returncode:
            raise RuntimeError('Official signing key import failed.')
        result = subprocess.run(options + ['--status-fd', '1', '--verify', argument(pathlib.Path(str(archive)+'.asc')), argument(archive)], capture_output=True)
        status = result.stdout.decode('utf-8', errors='strict')
        valid = re.findall(r'^\[GNUPG:\] VALIDSIG .+ ' + PIN + r'$', status, re.M)
        if result.returncode or len(valid) != 1 or re.search(r'\b(BADSIG|ERRSIG|EXPKEYSIG|EXPSIG|REVKEYSIG)\b', status):
            raise RuntimeError('Archive signature does not validate against the pinned official primary key.')

    inventory = {}
    with tarfile.open(archive, 'r:gz') as bundle:
        prepared = []
        for member in bundle.getmembers():
            name = pathlib.PurePosixPath(member.name)
            if name.is_absolute() or '..' in name.parts or '\\' in member.name or ':' in member.name:
                raise RuntimeError('Unsafe archive path.')
            if member.isdir():
                continue
            if not member.isfile() or member.size > 256 * 1024 * 1024:
                raise RuntimeError('Archive link/device/oversized file refused.')
            relative = name.relative_to('tor') if name.parts[0] == 'tor' else name
            if str(relative) in inventory:
                raise RuntimeError('Duplicate archive output.')
            content = bundle.extractfile(member).read()
            inventory[str(relative)] = hashlib.sha256(content).hexdigest().upper()
            prepared.append((relative, content))
        for required in ('tor.exe', 'data/geoip', 'data/geoip6', 'pluggable_transports/lyrebird.exe'):
            if required not in inventory:
                raise RuntimeError('Required Tor bundle resource absent: ' + required)
        # Only files from the signature-verified archive reach the package tree.
        for relative, content in prepared:
            output = target / str(relative)
            output.parent.mkdir(parents=True, exist_ok=True)
            output.write_bytes(content)
    manifest = dict(Schema=1, Version=args.tor_version, BundleVersion=args.bundle_version,
                    ArchiveSha256=hashlib.sha256(archive.read_bytes()).hexdigest().upper(),
                    SigningPrimaryFingerprint=PIN,
                    Source=f'https://dist.torproject.org/torbrowser/{args.bundle_version}/{archive.name}',
                    Files=inventory)
    if args.component_target:
        (target / 'tor-official.json').write_text(json.dumps(manifest, indent=2)+'\n', encoding='utf-8')
    else:
        (repo / 'src/NetCat.Engine/TrustedTor.json').write_text(json.dumps(manifest, indent=2)+'\n', encoding='utf-8')
        lock_path = repo / 'bin/modules.lock.json'
        entries = json.loads(lock_path.read_text(encoding='utf-8-sig'))
        entries = [entry for entry in entries if entry.get('key') != 'tor']
        entries.append(dict(key='tor', repo='torproject/tor', version=args.tor_version,
                            asset=archive.name, url=manifest['Source'], sha256=manifest['ArchiveSha256'].lower(),
                            verified='Official Tor OpenPGP VALIDSIG primary fingerprint; SHA-256 file inventory'))
        lock_path.write_text(json.dumps(entries, indent=2)+'\n', encoding='utf-8')
    if not args.component_target:
        (target / 'netcat-source.json').write_text(json.dumps({k:v for k,v in manifest.items() if k != 'Files'}, indent=2)+'\n', encoding='utf-8')
    print(json.dumps(dict(Verified=True, Version=args.tor_version, Files=len(inventory), ArchiveSha256=manifest['ArchiveSha256'])))


if __name__ == '__main__':
    main()
