"""Check app metadata and every bundled Mach-O's deployment floor."""
import argparse, json, plistlib, re, subprocess
from pathlib import Path

def version(value):
    parts=tuple(map(int,value.split('.')))
    return parts+(0,)*(3-len(parts))

def minimums(output):
    return re.findall(r'\bminos\s+([\d.]+)',output)+re.findall(
        r'cmd LC_VERSION_MIN_IPHONEOS\s+cmdsize \d+\s+version ([\d.]+)',output)

def audit(app, maximum):
    info=plistlib.loads((app/'Info.plist').read_bytes())
    result={'minimum_os':info.get('MinimumOSVersion'),'binaries':{},'errors':[]}
    if not result['minimum_os'] or version(result['minimum_os'])>version(maximum):
        result['errors'].append('App plist exceeds requested deployment target')
    for p in app.rglob('*'):
        if not p.is_file():continue
        with p.open('rb') as f:magic=f.read(4)
        if magic not in (b'\xcf\xfa\xed\xfe',b'\xce\xfa\xed\xfe',b'\xca\xfe\xba\xbe',b'\xbe\xba\xfe\xca'):continue
        values=minimums(subprocess.check_output(['otool','-l',str(p)],text=True))
        result['binaries'][str(p.relative_to(app))]=values
        if not values or any(version(v)>version(maximum) for v in values):result['errors'].append(str(p.relative_to(app)))
    if not result['binaries']:result['errors'].append('No executable Mach-O found')
    return result

if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('--app',type=Path,required=True);parser.add_argument('--maximum',default='14.0');parser.add_argument('--report',type=Path,required=True)
    args=parser.parse_args();result=audit(args.app,args.maximum);args.report.write_text(json.dumps(result,indent=2)+'\n');print(json.dumps(result));raise SystemExit(bool(result['errors']))
