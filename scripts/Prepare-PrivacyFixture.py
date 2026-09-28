"""Normalize a local excluded privacy fixture. Never prints values or reads keys.

Input: text containing subscription URLs and hosts-style Site-A lines, plus
adjacent .ovpn files. Subscription resolution is explicitly opt-in and reads
only those supplied HTTPS URLs into memory; no contents/URLs/errors are logged.
"""
import argparse
import base64
import ipaddress
import json
from pathlib import Path
import re
import urllib.parse
import urllib.request

def normalize(path, resolve=False):
    root=Path(__file__).resolve().parents[1]
    if path.resolve().is_relative_to(root): raise ValueError('External fixture required')
    text=path.read_text(encoding='utf-8-sig')
    if not text.strip(): raise ValueError('Empty input')
    sites=set(); endpoints=set(); topology=set()
    try:
        current=json.loads(text)
        if isinstance(current,dict):
            sites.update(current.get('KnownSiteADomains',[]))
            endpoints.update(current.get('KnownVpnEndpoints',[]))
            topology.update(current.get('KnownCorporateTopology',[]))
    except ValueError: pass
    def add_ip(value, target):
        try:
            if '/' in value: target.add(str(ipaddress.ip_network(value,strict=False)))
            else: target.add(str(ipaddress.ip_address(value)))
        except ValueError: pass
    def profile_hosts(payload):
        links=re.findall(r'(?:vless|vmess|trojan|ss)://[^\s<>"\']+',payload,re.I)
        if not links:
            try: payload=base64.b64decode(payload+'='*(-len(payload)%4)).decode('utf-8')
            except Exception: return 0
            links=re.findall(r'(?:vless|vmess|trojan|ss)://[^\s<>"\']+',payload,re.I)
        for link in links:
            try:
                parsed=urllib.parse.urlsplit(link)
                if parsed.scheme.lower()=='vmess':
                    encoded=link.split('://',1)[1];data=json.loads(base64.b64decode(encoded+'='*(-len(encoded)%4)))
                    host=data.get('add','')
                else: host=parsed.hostname or ''
                if host: endpoints.add(host.lower())
            except Exception: continue
        return len(links)
    urls=re.findall(r'https?://[^\s<>"\']+',text,re.I)
    for url in urls:
        endpoints.add(url) # Detect subscription token URL disclosure, not just its host.
        parsed=urllib.parse.urlsplit(url)
        if parsed.hostname:endpoints.add(parsed.hostname.lower())
    for line in text.splitlines():
        if '://' in line: continue
        for word in line.split():
            add_ip(word,topology)
            if re.fullmatch(r'(?:[A-Za-z0-9-]+\.)+[A-Za-z]{2,}',word):sites.add(word.lower())
    resolved=0;failed=0;profiles=profile_hosts(text)
    if resolve:
        for url in urls:
            if not url.lower().startswith('https://'):failed+=1;continue
            try:
                with urllib.request.urlopen(url,timeout=20) as response:
                    body=response.read(4*1024*1024+1)
                if len(body)>4*1024*1024:raise ValueError('Oversized subscription')
                found=profile_hosts(body.decode('utf-8-sig'));profiles+=found
                if found:resolved+=1
                else:failed+=1
            except Exception:failed+=1
    configs=0
    for config in path.parent.rglob('*.ovpn'):
        configs+=1;inside=False
        for line in config.read_text(encoding='utf-8-sig',errors='replace').splitlines():
            line=line.strip()
            if line.startswith('<'):
                inside=not line.startswith('</');continue
            if inside or line.startswith(('#',';')):continue
            words=line.split()
            if not words:continue
            if words[0]=='remote' and len(words)>1:endpoints.add(words[1])
            elif words[0] in ('ifconfig','route','route-gateway','dhcp-option'):
                for word in words[1:]:add_ip(word,topology)
                if words[0]=='route' and len(words)>2:
                    try:topology.add(str(ipaddress.ip_network(words[1]+'/'+words[2],strict=False)))
                    except ValueError:pass
    if not sites or not endpoints or not topology:raise ValueError('Incomplete categories')
    backup=path.with_name('privacy-input.private.txt')
    if not backup.exists():backup.write_text(text,encoding='utf-8')
    data={'KnownSiteADomains':sorted(sites),'KnownVpnEndpoints':sorted(endpoints),'KnownCorporateTopology':sorted(topology)}
    path.write_text(json.dumps(data,indent=2),encoding='utf-8')
    return {'CategoryCounts':{k:len(v) for k,v in data.items()},'OpenVpnConfigsParsed':configs,'SubscriptionProfilesParsed':profiles,'SubscriptionsResolved':resolved,'SubscriptionsNotResolved':failed,'ValuesDisclosed':0}

if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('fixture',type=Path);parser.add_argument('--resolve-subscriptions',action='store_true');args=parser.parse_args()
    try: print(json.dumps(normalize(args.fixture,args.resolve_subscriptions)))
    except Exception: print('{"Status":"Blocked","Reason":"Fixture normalization failed; secret input preserved"}');raise SystemExit(1)
