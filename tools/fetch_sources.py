import pathlib, urllib.request, http.cookiejar, json, re
from lxml import html
ROOT=pathlib.Path(__file__).resolve().parents[1]
CACHE=ROOT/'tools'/'source-cache'
CACHE.mkdir(parents=True,exist_ok=True)
PAPERS={2026:'1775360736655',2025:'1743902345318',2024:'1716870708395',2023:'1678839703678',2022:'1659959414716',2021:'1649394371292',2020:'16133984703700v9',2019:'15602554638660hl',2018:'1525871084534',2017:'1494319602283',2016:'1560255463868u0r'}
BASE='https://gwy.gkzhenti.cn/'
def session(year):
    jar=http.cookiejar.MozillaCookieJar(str(CACHE/(str(year)+'-session.txt')))
    if pathlib.Path(jar.filename).exists(): jar.load(ignore_discard=True,ignore_expires=True)
    op=urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
    return jar,op
def get(op,url):
    return op.open(url,timeout=35).read()
def prepare():
    cards=[]; summary=[]
    for year,pid in PAPERS.items():
        jar,op=session(year)
        for kind in ['paper','answer','explain']:
            file=CACHE/(str(year)+'-'+kind+'.html')
            if file.exists(): raw=file.read_text(encoding='utf-8')
            else:
                raw=get(op,BASE+kind+'/'+pid).decode('utf-8'); file.write_text(raw,encoding='utf-8')
            doc=html.fromstring(raw)
            cap=doc.xpath('//img[contains(@src,"captcha/math")]/@src')
            if cap and kind=='explain':
                raw=get(op,BASE+kind+'/'+pid).decode('utf-8');file.write_text(raw,encoding='utf-8');doc=html.fromstring(raw)
                cap=doc.xpath('//img[contains(@src,"captcha/math")]/@src')
                if cap:
                    svg=get(op,urllib.request.urljoin(BASE,cap[0])).decode('utf-8')
                    (CACHE/(str(year)+'-captcha.svg')).write_text(svg,encoding='utf-8')
                    cards.append('<div><b>'+str(year)+'</b>'+svg+'</div>')
            summary.append({'year':year,'kind':kind,'chars':len(raw),'needsVerification':bool(cap)})
        jar.save(ignore_discard=True,ignore_expires=True)
    sheet='<html><meta charset="utf-8"><style>body{display:grid;grid-template-columns:repeat(4,185px);gap:8px;background:white}div{height:95px;border:1px solid #ddd}b{display:block}</style>'+''.join(cards)+'</html>'
    (CACHE/'verification-sheet.html').write_text(sheet,encoding='utf-8')
    print(json.dumps(summary,ensure_ascii=False))
def verify(values):
    for entry in values:
        year,answer=map(int,entry.split('='));jar,op=session(year)
        raw=get(op,BASE+'explain/'+PAPERS[year]+'?mathcode='+str(answer)).decode('utf-8')
        path=CACHE/(str(year)+'-explain.html');path.write_text(raw,encoding='utf-8')
        jar.save(ignore_discard=True,ignore_expires=True)
        doc=html.fromstring(raw);count=len(doc.xpath('//div[contains(concat(" ",normalize-space(@class)," ")," left ")]'))
        print(json.dumps({'year':year,'explanations':count,'captcha':bool(doc.xpath('//img[contains(@src,"captcha")]'))}))
        if count==0: raise RuntimeError('Normal verification did not produce explanations')
if __name__=='__main__':
    import sys
    if len(sys.argv)>1: verify(sys.argv[1:])
    else: prepare()