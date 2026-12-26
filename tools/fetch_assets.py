import concurrent.futures, hashlib, json, mimetypes, pathlib, urllib.request, urllib.parse
from lxml import html
ROOT=pathlib.Path(__file__).resolve().parents[1]
CACHE=ROOT/'tools'/'source-cache'
OUT=ROOT/'knowledge-bank'/'assets'
OUT.mkdir(parents=True,exist_ok=True)
urls=set()
for source in sorted(CACHE.glob('*-paper.html')):
    doc=html.fromstring(source.read_text(encoding='utf-8'))
    for raw in doc.xpath('//div[@id="printcontent"]//img/@src'):
        url=urllib.parse.urljoin('https://gwy.gkzhenti.cn/',raw)
        if urllib.parse.urlsplit(url).hostname!='upload.gkzhenti.cn': continue
        urls.add(url)
def download(url):
    key=hashlib.sha256(url.encode()).hexdigest()[:24]
    req=urllib.request.Request(url,headers={'User-Agent':'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130 Safari/537.36','Accept':'image/avif,image/webp,image/apng,image/svg+xml,image/*,*/*;q=0.8'})
    with urllib.request.urlopen(req,timeout=25) as r:
        data=r.read(12*1024*1024+1);ctype=r.headers.get_content_type()
    if len(data)>12*1024*1024: return {'url':url,'status':'too-large','bytes':len(data)}
    if not ctype.startswith('image/'): return {'url':url,'status':'not-image','type':ctype,'bytes':len(data)}
    ext=mimetypes.guess_extension(ctype) or pathlib.Path(urllib.parse.urlsplit(url).path).suffix or '.bin'
    if ext=='.jpe': ext='.jpg'
    path=OUT/(key+ext);path.write_bytes(data)
    return {'url':url,'file':path.name,'bytes':len(data),'type':ctype,'status':'ok'}
results=[]
with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
    futs={pool.submit(download,url):url for url in sorted(urls)}
    for f in concurrent.futures.as_completed(futs):
        try: results.append(f.result())
        except Exception as e: results.append({'url':futs[f],'status':'error','error':str(e)[:300]})
results.sort(key=lambda x:x['url'])
(OUT/'manifest.json').write_text(json.dumps(results,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps({'uniqueUrls':len(urls),'success':sum(x['status']=='ok' for x in results),'failure':sum(x['status']!='ok' for x in results),'bytes':sum(x.get('bytes',0) for x in results),'failures':[x for x in results if x['status']!='ok'][:20]},ensure_ascii=False))