import json, base64, io, re, sys, html
from PIL import Image
D, sheet, out = sys.argv[1], sys.argv[2], sys.argv[3]
meta = json.load(open(D + '/demo.json', encoding='utf-8'))
logo = re.search(r'x:Key="LogoGeometry"[^>]*Figures="([^"]+)"', open(sheet, encoding='utf-8').read()).group(1)
imgs = {}
for s in meta['sections']:
    for t in s['tabs']:
        for p in ([t] if t['kind'] == 'page' else t['items']):
            try: im = Image.open(f"{D}/{p['id']}.png").convert('RGB')
            except FileNotFoundError: continue
            b = io.BytesIO(); im.save(b, 'WEBP', quality=88, method=6)
            imgs[p['id']] = 'data:image/webp;base64,' + base64.b64encode(b.getvalue()).decode()
c = meta['colors']
data = json.dumps({'sections': meta['sections'], 'imgs': imgs, 'version': meta['version'], 'search': meta['search']}, ensure_ascii=False)
page = open(sys.argv[4], encoding='utf-8').read()
page = page.replace('/*DATA*/null', data).replace('LOGO_PATH', logo)
for k, v in c.items(): page = page.replace('{{' + k + '}}', v)
open(out, 'w', encoding='utf-8').write(page)
print(len(page) // 1024, 'KB', len(imgs), 'pages')
