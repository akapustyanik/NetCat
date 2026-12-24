"""Independent cryptography/ZIP/file inventory validation; no signing keys read."""
import hashlib,json,pathlib,zipfile
from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PublicKey

root=pathlib.Path(__file__).resolve().parents[2]
folder=root/'artifacts/NetCat-GlobalTor-20261105-final'
package=root/'artifacts/NetCat-GlobalTor-TestPackage-20261105-final'
raw=(package/'release-manifest.json').read_bytes()
Ed25519PublicKey.from_public_bytes(bytes.fromhex((root/'src/NetCat.Updater/ReleasePublicKey.hex').read_text().strip())).verify((package/'release-manifest.sig').read_bytes(),raw)
manifest=json.loads(raw)
archive=package/manifest['Package']['Name']
assert hashlib.sha256(archive.read_bytes()).hexdigest().lower()==manifest['Package']['Sha256'].lower()
files=[f for c in manifest['Components'] for f in c['Files']]+manifest['ExtraFiles']
expected={f['Path']:f['Sha256'].lower() for f in files}
assert len(expected)==len(files)
actual={p.relative_to(folder).as_posix() for p in folder.rglob('*') if p.is_file()}
assert actual==set(expected)
with zipfile.ZipFile(archive) as zipped:
    assert set(zipped.namelist())==set(expected)
    assert len(zipped.namelist())==len(expected)
    for name,digest in expected.items():
        assert '..' not in pathlib.PurePosixPath(name).parts and not pathlib.PurePosixPath(name).is_absolute()
        assert hashlib.sha256(zipped.read(name)).hexdigest()==digest
        assert hashlib.sha256((folder/name).read_bytes()).hexdigest()==digest
        assert pathlib.Path(name).suffix.lower() not in ('.dpapi','.nckey','.pfx','.log','.db','.dmp','.pcap','.etl')
stock=json.loads((root/'src/NetCat.Engine/TrustedTor.json').read_text(encoding='utf-8-sig'))['Files']
for name,digest in stock.items():
    assert hashlib.sha256((folder/'modules/tor'/name).read_bytes()).hexdigest().lower()==digest.lower()
result={'Version':manifest['Version'],'Ed25519SignatureValid':True,'ArchiveHashMatches':True,'ExactFileSet':True,'VerifiedFiles':len(expected),'OfficialTorStockFiles':len(stock),'ArchiveSha256':hashlib.sha256(archive.read_bytes()).hexdigest().upper(),'Scope':'Local test package only; not published'}
(root/'artifacts/NETCAT_20261105/standalone-package-verified.json').write_text(json.dumps(result,indent=2)+'\n')
print(json.dumps(result))
