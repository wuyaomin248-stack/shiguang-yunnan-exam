import collections, hashlib, json, pathlib, re, unicodedata
from urllib.parse import urljoin
from lxml import html
ROOT=pathlib.Path(__file__).resolve().parents[1]
SRC=ROOT/'tools'/'source-cache'; BANK=ROOT/'knowledge-bank'; DATA=BANK/'data'; ASSETS=BANK/'assets'
DATA.mkdir(parents=True,exist_ok=True)
PAPERS={2026:'1775360736655',2025:'1743902345318',2024:'1716870708395',2023:'1678839703678',2022:'1659959414716',2021:'1649394371292',2020:'16133984703700v9',2019:'15602554638660hl',2018:'1525871084534',2017:'1494319602283',2016:'1560255463868u0r'}
def norm(value): return re.sub(r'\s+',' ',unicodedata.normalize('NFKC',value or '')).strip()
def module(section):
    for phrase,name in [('政治理论','政治理论'),('言语理解','言语理解'),('数量关系','数量关系'),('判断推理','判断推理'),('资料分析','资料分析'),('常识判断','常识判断')]:
        if phrase in (section or ''): return name
    return '综合训练'
def topic_for(subject,stem,options,images):
    t=stem+' '+' '.join(options)
    groups={'资料分析':[('增长率与基期量',['增长率','同比','基期','增幅','增速','比上年']),('比重与占比',['占比','比重','占该年','占同期']),('平均数与倍数',['平均','均值','倍']),('表格图表判断',['图表','图中','哪一图','不能从','能够从','推出'])],
    '数量关系':[('工程效率',['工程','合作','效率']),('行程问题',['行程','速度','相遇','追及']),('比例百分数',['比例','百分','折扣','利润']),('排列组合概率',['概率','随机','排列','组合']),('几何空间',['面积','体积','边长','圆锥','图中']),('数列计算',['数列','连续整数'])],
    '言语理解':[('逻辑填空',['填入','依次填入']),('片段阅读',['主旨','主要讲述','主要说明','意在']),('语句表达',['排序','衔接','语句']),('语义理解',['词语','成语','词义'])],
    '常识判断':[('法律法治',['法律','法治','劳动合同','刑法','消费者']),('经济管理',['经济','市场','企业','产业']),('历史文化',['历史','文化','朝代','诗句']),('科技生活',['科技','科学','人体','电磁','生物'])],
    '政治理论':[('理论原文与表述',['总书记指出','报告指出','重要讲话']),('多项表述辨析',['几项','正确的有','有几项','①']),('理论与实践',['实践','发展','治理'])],
    '判断推理':[('图形推理',['图形','图案','折叠','正方体','问号处','立体']),('定义判断',['根据上述定义','定义是指','下列属于','属于上述定义']),('类比推理',['相当于','∶','：']),('逻辑判断',['前提','支持','削弱','不能推出','可以推出','结论'])]} 
    for label,words in groups.get(subject,[]):
        if any(word in t for word in words): return label
    return '综合练习'
def parse_answers(year):
    doc=html.fromstring((SRC/(str(year)+'-answer.html')).read_text(encoding='utf-8'));result={}
    for node in doc.xpath('//div[@id="printcontent"]//*[contains(@class,"col-xs-1-5")]'):
        match=re.match(r'\s*(\d+)\s*[、.]\s*([A-F]+)',norm(node.text_content()))
        if match: result[int(match.group(1))]=match.group(2)
    return result
def parse_explanations(year):
    file=SRC/(str(year)+'-explain.html')
    if not file.exists(): return {}
    doc=html.fromstring(file.read_text(encoding='utf-8'))
    if doc.xpath('//img[contains(@src,"captcha/math")]'): return {}
    result={}
    rows=doc.xpath('//div[@id="printcontent"]//div[contains(concat(" ",normalize-space(@class)," ")," row ")]')
    for row in rows:
        nums=row.xpath('./div[contains(concat(" ",normalize-space(@class)," ")," left ")]/text()')
        if not nums: continue
        try: number=int(norm(nums[0]))
        except ValueError: continue
        rhs=row.xpath('./div[contains(concat(" ",normalize-space(@class)," ")," right ")]')
        if rhs:
            text=norm(' '.join(rhs[0].itertext()))
            if len(text)>20: result[number]=text
    return result
def load_assets():
    path=ASSETS/'manifest.json'
    if not path.exists(): return {}
    data=json.loads(path.read_text(encoding='utf-8'))
    return {item['url']:item['file'] for item in data if item.get('status')=='ok' and item.get('file')}
def parse_year(year,pid,asset_map):
    doc=html.fromstring((SRC/(str(year)+'-paper.html')).read_text(encoding='utf-8')); keys=parse_answers(year); explanations=parse_explanations(year)
    current=''; questions=[]; rejected=[]
    rows=doc.xpath('//div[@id="printcontent"]//div[contains(concat(" ",normalize-space(@class)," ")," row ")]')
    for row in rows:
        headers=row.xpath('.//*[contains(concat(" ",normalize-space(@class)," ")," subtitle ")]')
        if headers: current=norm(headers[0].text_content()); continue
        num_nodes=row.xpath('./div[contains(concat(" ",normalize-space(@class)," ")," left ")]/text()')
        if not num_nodes: continue
        try: number=int(norm(num_nodes[0]))
        except ValueError: continue
        rhs=row.xpath('./div[contains(concat(" ",normalize-space(@class)," ")," right ")]'); box=rhs[0] if rhs else row
        stem=norm(' '.join(p.text_content() for p in box.xpath('./p')))
        if '题目正在全力以赴征集' in stem or '题干暂无' in stem:
            rejected.append({'year':year,'number':number,'reason':'source item explicitly missing'}); continue
        choices=[]
        for item in box.xpath('.//div[contains(@class,"col-xs-")]'):
            class_name=' '.join(item.get('class','').split())
            if class_name.endswith('left') or class_name.endswith('right'): continue
            text=norm(item.text_content()); match=re.match(r'^([A-F])[、.．:：]\s*(.*)$',text)
            if not match: continue
            opt_images=[]
            for source in item.xpath('.//img/@src'):
                url=urljoin('https://gwy.gkzhenti.cn/',source); asset=asset_map.get(url)
                if asset: opt_images.append('assets/'+asset)
            choices.append({'key':match.group(1),'text':match.group(2) or ('图示选项，见配图' if opt_images else ''),'images':opt_images})
        answer=keys.get(number,'')
        if len(choices)!=4 or {choice['key'] for choice in choices}!=set('ABCD') or not answer:
            rejected.append({'year':year,'number':number,'reason':'incomplete options or answer key','optionCount':len(choices)}); continue
        image_paths=[]
        for source in row.xpath('.//img/@src'):
            url=urljoin('https://gwy.gkzhenti.cn/',source); asset=asset_map.get(url)
            if asset: image_paths.append('assets/'+asset)
        subject=module(current); opts=[choice['text'] for choice in choices]; topic=topic_for(subject,stem,opts,image_paths)
        qid='yn-'+str(year)+'-'+str(number)
        questions.append({'id':qid,'year':year,'number':number,'exam':'云南省考','paper':'行测','subject':subject,'topic':topic,'sectionTitle':current,'stem':stem,'options':choices,'answer':answer,'answerType':'single-choice','explanation':explanations.get(number,''),'explanationStatus':'source-explanation' if number in explanations else 'answer-key-only','sourceType':'考生回忆版/公开真题库','sourceLabel':str(year)+'年云南省考行测（网友回忆版）','sourceUrl':'https://gwy.gkzhenti.cn/paper/'+pid,'answerSourceUrl':'https://gwy.gkzhenti.cn/answer/'+pid,'imagePaths':image_paths,'scoreable':True})
    return questions,rejected
def main():
    asset_map=load_assets(); questions=[]; rejected=[]
    for year,pid in PAPERS.items():
        year_items,year_bad=parse_year(year,pid,asset_map); questions.extend(year_items);rejected.extend(year_bad)
    unique=[]; seen={}
    for q in questions:
        normalize=lambda value:re.sub(r'[^0-9a-z\u4e00-\u9fff]+','',value.lower())
        signature=str(q['year'])+'|'+normalize(q['stem'])+'|'+'|'.join(normalize(x['key']+x['text'])+'+'.join(x['images']) for x in q['options'])+'|'+'|'.join(q['imagePaths'])
        if signature in seen:
            rejected.append({'year':q['year'],'number':q['number'],'reason':'duplicate full stem/options/image signature','duplicateOf':seen[signature]});continue
        seen[signature]=q['id'];unique.append(q)
    knowledge=build_knowledge(); essays=build_essays()
    for name,value in [('questions.json',unique),('knowledge.json',knowledge),('essays.json',essays)]:
        (DATA/name).write_text(json.dumps(value,ensure_ascii=False,separators=(',',':')),encoding='utf-8')
    stats={'questionCount':len(unique),'knowledgeCount':len(knowledge),'essayPaperCount':len(essays),'years':sorted({q['year'] for q in unique}),'bySubject':dict(collections.Counter(q['subject'] for q in unique)),'byYear':dict(sorted(collections.Counter(str(q['year']) for q in unique).items())),'answerKeyOnly':sum(q['explanationStatus']=='answer-key-only' for q in unique),'sourceExplained':sum(q['explanationStatus']=='source-explanation' for q in unique),'questionImageRefs':sum(len(q['imagePaths'])+sum(len(o['images']) for o in q['options']) for q in unique),'assetsDownloaded':len(asset_map),'rejectedItems':rejected}
    (DATA/'bank-meta.json').write_text(json.dumps(stats,ensure_ascii=False,indent=2),encoding='utf-8')
    runtime={'questions':unique,'knowledge':knowledge,'essays':essays,'meta':{k:v for k,v in stats.items() if k!='rejectedItems'}}
    (BANK/'bank-data.js').write_text('window.YUNNAN_BANK='+json.dumps(runtime,ensure_ascii=False,separators=(',',':'))+';\n',encoding='utf-8')
    print(json.dumps({k:v for k,v in stats.items() if k!='rejectedItems'}|{'rejectedCount':len(rejected),'rejectedSample':rejected[:20],'dataBytes':{x:(DATA/x).stat().st_size for x in ['questions.json','knowledge.json','essays.json','bank-meta.json']},'runtimeBytes':(BANK/'bank-data.js').stat().st_size},ensure_ascii=False))
def build_knowledge():
    path=DATA/'knowledge.json'
    if not path.exists(): return []
    values=json.loads(path.read_text(encoding='utf-8'))
    if not isinstance(values,list): raise ValueError('knowledge.json must be a list')
    detail_file=DATA/'knowledge-methods.json'
    if detail_file.exists():
        methods=json.loads(detail_file.read_text(encoding='utf-8'))['modules']
        counts={}
        for item in values:
            index=counts.get(item['subject'],0)
            entries=methods.get(item['subject'],[])
            if not entries: raise ValueError('knowledge method missing for '+item['subject'])
            item['content']=item['content']+'\n\n## 专项方法、微型例与易错点\n'+entries[index%len(entries)]+'\n\n## 自测检查\n\u25a1 能说清本题考查什么；\u25a1 能写出判定步骤或计算式；\u25a1 能指出错误选项错在主体、范围、前提、分母、关系方向或数值哪一处。真题编号与来源链接在题库中可回查。'
            counts[item['subject']]=index+1
    ids=set()
    for item in values:
        required=('id','subject','title','content','tags','source')
        if not all(item.get(key) for key in required): raise ValueError('knowledge item missing required fields')
        if item['id'] in ids: raise ValueError('duplicate knowledge ID: '+item['id'])
        ids.add(item['id'])
    return values

def build_essays():
    values=[]
    sources={
      '2023-essay-city.html':(2023,'州市卷','1758335702333'),
      '2023-essay-county.html':(2023,'县乡卷','1706852967948'),
      '2024-essay-city.html':(2024,'州市卷','1723610468924'),
      '2024-essay-county.html':(2024,'县乡卷','1754208797043'),
      '2025-essay-county.html':(2025,'县乡卷','1754208814610')}
    for file,(year,paper_type,pid) in sources.items():
        path=SRC/file
        if not path.exists(): continue
        doc=html.fromstring(path.read_text(encoding='utf-8'))
        roots=doc.xpath('//div[@id="printcontent"]')
        if not roots: continue
        title=norm(' '.join(doc.xpath('//div[@id="printcontent"]/h3/text()'))) or (str(year)+'云南申论·'+paper_type)
        mode=''; instructions=[]; materials=[]; current_material=None; pending_tasks=[]
        for el in roots[0]:
            if not isinstance(el.tag,str): continue
            text=norm(el.text_content())
            if el.tag=='h2' and '给定材料' in text: mode='materials'; current_material=None; continue
            if el.tag=='h2' and '作答要求' in text: mode='tasks'; current_material=None; continue
            if el.tag=='p' and re.match(r'^材料\s*\d+',text):
                heading=re.match(r'^(材料\s*\d+)',text).group(1)
                current_material={'heading':heading,'paragraphs':[]};materials.append(current_material);mode='materials';continue
            if el.tag!='p': continue
            if mode=='materials' and current_material is not None: current_material['paragraphs'].append(text)
            elif mode=='tasks': instructions.append(text)
        for instruction in instructions:
            match=re.match(r'^([一二三四])、',instruction)
            if match:
                ordinal={'一':1,'二':2,'三':3,'四':4}[match.group(1)]
                pending_tasks.append({'number':ordinal,'text':instruction})
            elif pending_tasks: pending_tasks[-1]['text']+=' '+instruction
        values.append({'id':'essay-'+str(year)+'-'+paper_type,'year':year,'paperType':paper_type,'title':title,'sourceType':'公开回忆版/公开题库','sourceUrl':'https://gwy.gkzhenti.cn/paper/'+pid,'durationMinutes':150,'scoreable':'writing','materials':materials,'tasks':pending_tasks,'notice':'考生回忆版，可能存在内容遗漏；对照下载包中的试卷并以来源页为准。','rubric':{'sourceBased':'作答要点可定位到给定材料，材料间不矛盾','structure':'先结论或总括，再分条组织要点/问题/措施','wordCount':'依据题目要求的字数区间检查','review':'记录遗漏的材料依据、逻辑断点、格式和字数'}})
    return values

if __name__=='__main__': main()
