import os
os.environ.setdefault('OPENBLAS_NUM_THREADS','1')
os.environ.setdefault('OMP_NUM_THREADS','1')
import difflib,unicodedata,collections,time,functools
import cv2,numpy as np,json,zipfile,re,csv,argparse,pathlib
from PIL import Image
from io import BytesIO
import sys
import traceback
import threading, queue
for stream in (sys.stdout,sys.stderr):
 if stream is not None and hasattr(stream,"reconfigure"):stream.reconfigure(encoding="utf-8",errors="backslashreplace")
P=pathlib.Path(sys.executable if getattr(sys,'frozen',False) else __file__).resolve().parent

@functools.lru_cache(maxsize=8192)
def norm(s): return re.sub(r'\s+','',unicodedata.normalize('NFKC',s))
RELIC_NAMES={norm(n) for n in ["미확인 유물(고려)(거래불가)","미확인 유물(광려산)(거래불가)","천계의 미확인 유물(거래불가)","천계의 미확인 유물(火)(거래불가)","천계의 미확인 유물(水)(거래불가)","천계의 미확인 유물(風)(거래불가)","천계의 미확인 유물(雷)(거래불가)"]}
def relic_prices(rows):
 for r in rows:
  if norm(r['name']) in RELIC_NAMES:r.update(include_profit=True,profit_price=2000000)
 return rows

def template(im):
 rgb=im[:,:,:3].copy(); alpha=im[:,:,3].astype(np.float32)/255
 if alpha.min()>.95:
  white=(rgb.min(2)>225).astype('uint8'); _,lab=cv2.connectedComponents(white); ids=np.unique(np.r_[lab[0],lab[-1],lab[:,0],lab[:,-1]]); ids=ids[ids!=0]; alpha[np.isin(lab,ids)]=0
 rgb=rgb[:,:,::-1]; rgb=(rgb*alpha[:,:,None]+20*(1-alpha[:,:,None])).astype('uint8')
 return rgb,alpha

def load(rows=None):
 groups=[]; templates=[]; masks=[]
 with zipfile.ZipFile(P/'CEX_DB_Final_v1.0.zip') as z:
  if rows is None:rows=relic_prices(json.loads(z.read('items.json')))
  by={str(r['id']):r for r in rows}
  for g in json.loads(z.read('image-index.json')):
   im=np.array(Image.open(BytesIO(z.read(g['image_file']))).convert('RGBA')); rgb,alpha=template(im)
   groups.append([by[str(i)] for i in g['candidate_ids'] if str(i) in by]); templates.append(cv2.resize(rgb,(32,32)).astype('float32')/255); masks.append(cv2.resize(alpha,(32,32)))
 return np.array(templates),np.array(masks),groups



class NameIndex(collections.defaultdict):
 def __init__(self):
  super().__init__(list);self.resolve_cache=collections.OrderedDict();self.cached_families=None;self.db_rows=None

def database():
 with zipfile.ZipFile(P/'CEX_DB_Final_v1.0.zip') as z:
  rows=relic_prices(json.loads(z.read('items.json'))); by={str(r['id']):r for r in rows}; names=NameIndex();names.db_rows=rows
  for r in rows: names[norm(r['name'])].append(r)
  for a in json.loads(z.read('aliases.json')):
   r=by.get(str(a['target_id']))
   if r and r not in names[norm(a['name'])]: names[norm(a['name'])].append(r)
 return names

PAT=re.compile(r'\[((?:\[[^\[\]]{1,30}\])?[^\[\]]{2,65})\]\s*(\d{1,4})\s*[개매게]\s*를\s*(획득|확득|획특|획독)')
def messages(text):
 text=norm(text.replace(' | ',' '))
 # Repair only nested brackets inside a short elemental suffix, with a full pickup envelope.
 text=re.sub(r'(\[[^\[\]]{1,30}\]님이\[[^\[\]()]{2,55}\()\[([^\[\]()]{0,3}\)\]\d{1,4}[개매게]를(?:획득|확득|획특|획독))',r'\g<1>\g<2>',text)
 return [(m[1],int(m[2]),m[3]) for m in PAT.finditer(text) if int(m[2])>0]

ELEMENT_SUFFIX=re.compile(r'^(.+)\(([火水風雷土])\)$')
def element_families(names):
 families=collections.defaultdict(dict)
 for rr in names.values():
  for r in rr:
   m=ELEMENT_SUFFIX.fullmatch(norm(r['name']))
   if m:
    families[family_key_for(r['name'])][str(r['id'])]=r
   elif family_key_for(r['name'])=='작은속성석':
    families['작은속성석'][str(r['id'])]=r
 return {k:list(v.values()) for k,v in families.items()}

@functools.lru_cache(maxsize=8192)
def family_key_for(name):
 k=norm(name).split('(',1)[0].rstrip(')')
 if re.fullmatch(r'고대(?:.*의)?인장',k):return '고대인장'
 if re.fullmatch(r'작은(?:.*의)?속성석',k):return '작은속성석'
 return k

def resolve(name,names,families=None):
 k=norm(name)
 # Only cache the immutable database and its stable family index, not callers' mutable test dictionaries.
 if isinstance(names,NameIndex) and families is not None:
  if names.cached_families is not families:
   names.cached_families=families;names.resolve_cache.clear()
  cache=names.resolve_cache
  if k in cache:
   cache.move_to_end(k);return cache[k]
  result=resolve_uncached(k,names,families)
  cache[k]=result
  if len(cache)>8192:cache.popitem(last=False)
  return result
 return resolve_uncached(k,names,families)

# Unlike crystals, each seal has a unique Korean name before the element.
SEAL_NAME=re.compile(r'(고대(?:땅|물|불|바람|뇌)의인장)(?:\([^()]{0,3}\)?|\))?')

def korean_seal(k,rows):
 m=SEAL_NAME.fullmatch(k)
 if not m:return None
 hits=[r for r in rows if norm(r['name']).split('(',1)[0]==m[1]]
 return hits[0] if len(hits)==1 else None

def resolve_uncached(k,names,families):
 if k=='혈질려' and '철질려' in names:return names['철질려'],'fuzzy'
 if k in names and ('거래불가' in k or '주술비법' in k):
  rows=names[k];return (rows,'exact') if len(rows)==1 else ([], 'unknown')
 if re.search(r'\(?(?:거래[불물]가|어래불가)(?:\)|키|기)?$',k):return [],'excluded_notice'
 if '주술비법' in k:return [],'unknown'
 if families is None:families=element_families(names)
 stem=family_key_for(k)
 # All elemental suffixes, including apparently correct OCR, require artwork.
 # A bare stem is eligible only when it is not itself an exact non-element item.
 if stem=='고대인장':
  seal=korean_seal(k,families.get(stem,()))
  if seal:return [seal],'exact'
 if stem in families:
  return families[stem],'attribute'
 if stem=='현자의원식' and '현자의원석' in families:
  return families['현자의원석'],'attribute'
 if k in names:return names[k],'exact'
 # Preserve elemental suffix ambiguity: never guess a corrupted attribute.
 if '(' in k or ')' in k:
  stem=k.split('(')[0]
  family=[r for key,rr in names.items() if key.startswith(stem+'(') for r in rr if ELEMENT_SUFFIX.fullmatch(norm(r['name']))]
  unique={str(r['id']):r for r in family}
  return list(unique.values()),'attribute' if unique else 'unknown_attribute'
 # Compare decomposed Hangul; require artwork before counting any fuzzy candidate.
 j=unicodedata.normalize('NFD',k)
 scores=sorted(((difflib.SequenceMatcher(None,j,unicodedata.normalize('NFD',n)).ratio(),n) for n in names if abs(len(n)-len(k))<=2 and '(' not in n and '주술비법' not in n),reverse=True)
 if scores and scores[0][0]>=.78:
  candidates={}
  for score,n in scores[:5]:
   if score<max(.78,scores[0][0]-.08):continue
   for r in names[n]:candidates[str(r['id'])]=r
  if candidates:return list(candidates.values()),'fuzzy'

 return [],'unknown'

def equal_family(rows):
 return bool(rows and value(rows)>0 and len({r.get('profit_price') for r in rows})==1)

def value(rows):
 if not rows or any(not r.get('include_profit') or not isinstance(r.get('profit_price'),int) or r['profit_price']<=0 for r in rows):return 0
 return min(r['profit_price'] for r in rows)


import hashlib, urllib.request
URL='https://huggingface.co/Rheechan/paddleocr-v5-korean-onnx/resolve/main/'
FILES={'rec.onnx':'322f140154c820fcb83c3d24cfe42c9ec70dd1a1834163306a7338136e4f1eaa','dict.txt':'a88071c68c01707489baa79ebe0405b7beb5cca229f4fc94cc3ef992328802d7'}
def setup():
 for name,digest in FILES.items():
  path=P/name
  if not path.exists():
   print('Downloading',name,flush=True)
   urllib.request.urlretrieve(URL+name,str(path)+'.tmp')
   tmp=pathlib.Path(str(path)+'.tmp')
   if hashlib.sha256(tmp.read_bytes()).hexdigest()!=digest:raise RuntimeError('Download checksum mismatch: '+name)
   tmp.replace(path)
  if hashlib.sha256(path.read_bytes()).hexdigest()!=digest:raise RuntimeError('Checksum mismatch: '+name)
class Reader:
 def __init__(self):
  import onnxruntime as ort
  setup()
  opt=ort.SessionOptions();opt.intra_op_num_threads=1;opt.inter_op_num_threads=1
  self.session=ort.InferenceSession(str(P/'rec.onnx'),sess_options=opt,providers=['CPUExecutionProvider'])
  self.input=self.session.get_inputs()[0];self.h=self.input.shape[2] if isinstance(self.input.shape[2],int) else 48
  self.chars=(P/'dict.txt').read_text(encoding='utf-8-sig').splitlines();self.labels=['']+self.chars;self.labels_space=self.labels+[' ']
  self.spans=collections.OrderedDict();self.cache=collections.OrderedDict();self.numeric_cache=collections.OrderedDict();self.numeric_hits=0;self.calls=0;self.hits=0;self.seconds=0
  self.resize_buffer=None;self.fixed_buffer=None;self.input_buffer=None;self.last_key=None
  self.clahe=cv2.createCLAHE(clipLimit=2.0,tileGridSize=(8,2))
 def read(self,im):
  w=max(32,min(1600,round(im.shape[1]*self.h/im.shape[0])))
  if self.resize_buffer is None or self.resize_buffer.shape!=(self.h,w):
   self.resize_buffer=np.empty((self.h,w),np.uint8)
  im=cv2.resize(im,(w,self.h),dst=self.resize_buffer,interpolation=cv2.INTER_CUBIC)
  fixed=self.input.shape[3]
  if isinstance(fixed,int):
   if self.fixed_buffer is None or self.fixed_buffer.shape!=(self.h,fixed):
    self.fixed_buffer=np.empty((self.h,fixed),np.uint8)
   im=cv2.resize(im,(fixed,self.h),dst=self.fixed_buffer)
  key=hashlib.sha256(im.tobytes()+str(im.shape).encode()).digest()
  self.last_key=key
  if key in self.cache:
   self.hits+=1;self.cache.move_to_end(key)
   if key in self.spans:self.spans.move_to_end(key)
   return self.cache[key]
  # Reuse numeric-only OCR only when glyph silhouette and grayscale are nearly identical.
  nk=hashlib.sha256(np.packbits(im<180).tobytes()+str(im.shape).encode()).digest()
  old=self.numeric_cache.get(nk)
  if old is not None:
   delta=np.abs(im.astype(np.int16)-old[0].astype(np.int16))
   if delta.max()<=12 and delta.mean()<=1.0:
    self.last_key=None;self.numeric_hits+=1;self.numeric_cache.move_to_end(nk);return old[1]
  shape=(1,3,*im.shape)
  if self.input_buffer is None or self.input_buffer.shape!=shape:self.input_buffer=np.empty(shape,np.float32)
  x=self.input_buffer
  np.copyto(x,im[None,None,:,:]);x/=127.5;x-=1
  start=time.perf_counter();y=self.session.run(None,{self.input.name:x})[0][0];self.seconds+=time.perf_counter()-start;self.calls+=1
  chars=self.labels_space if y.shape[-1]==len(self.labels)+1 else self.labels
  if y.shape[-1]!=len(chars):raise RuntimeError(f'Dictionary mismatch {y.shape[-1]} vs {len(chars)}')
  ids=y.argmax(-1);last=0;out=[]
  for i in ids:
   if i and i!=last:out.append(chars[i])
   last=i
  result=''.join(out);self.cache[key]=result
  spans=[];i=0
  while i<len(ids):
   j=i+1
   while j<len(ids) and ids[j]==ids[i]:j+=1
   if ids[i]:spans.extend([(i/len(ids),j/len(ids))]*len(chars[ids[i]]))
   i=j
  self.spans[key]=(result,spans)
  if len(self.spans)>1024:self.spans.popitem(last=False)
  if re.fullmatch(r'[0-9,. +%\-]+',result) and any(c.isdigit() for c in result):
   self.numeric_cache[nk]=(im.copy(),result)
   if len(self.numeric_cache)>128:self.numeric_cache.popitem(last=False)
  if len(self.cache)>1024:self.cache.popitem(last=False)
  return result
_TOP_KERNEL=np.ones((5,5),np.uint8)
_JOIN_KERNEL=np.ones((1,13),np.uint8)
def lines(crop, include_raw=False):
 lo=crop.min(2).astype(np.float32);hi=crop.max(2).astype(np.float32)
 light=np.clip(lo-np.maximum(0,hi*.7-lo),0,255).astype(np.uint8)
 top=cv2.morphologyEx(light,cv2.MORPH_TOPHAT,_TOP_KERNEL)
 mask=((top>22)&(light>95)).astype(np.uint8)
 joined=cv2.dilate(mask,_JOIN_KERNEL)
 _,_,stats,_=cv2.connectedComponentsWithStats(joined)
 boxes=[]
 for x,y,w,h,_ in stats[1:]:
  if w<85 or not 6<=h<=22:continue
  x0=max(0,x-3);y0=max(0,y-2);x1=min(crop.shape[1],x+w+3);y1=min(crop.shape[0],y+h+2)
  row=light[y0:y1,x0:x1];bg=cv2.GaussianBlur(row,(9,9),0)
  ink=np.clip((row.astype(float)-.65*bg-15)*2.4,0,255).astype(np.uint8)
  boxes.append((y,255-ink,crop[y0:y1,x0:x1]) if include_raw else (y,255-ink))
 return sorted(boxes,key=lambda a:a[0])
def valid_slot(roi):
 h,w=roi.shape[:2]
 if min(h,w)<40:return False
 b,g,r=cv2.split(roi.astype(np.int16))
 gold=(r>=59)&(g>=35)&(r-g>=7)&(r-g<55)&(g-b>=6)
 sides=[gold[:7,8:-8].max(0).mean(),gold[-7:,8:-8].max(0).mean(),gold[8:-8,:7].max(1).mean(),gold[8:-8,-7:].max(1).mean()]
 ring=np.zeros((h,w),bool);ring[10:-10,10:-10]=True;ring[20:-20,20:-20]=False
 dark=(roi.max(2)[ring]<65).mean()
 return dark>=.79 and min(sides)>=.12 and sum(v>=.82 for v in sides)>=3

def detect_slots(frame):
 # At normalized 1024x768, pickup frames occupy the upper central strip.
 b,g,r=cv2.split(frame[:105,300:725].astype(np.int16))
 mask=((r>=59)&(g>=35)&(r-g>=7)&(r-g<55)&(g-b>=6)).astype(np.float32)
 gray=cv2.cvtColor(frame[:105,300:725],cv2.COLOR_BGR2GRAY).astype(np.float32)
 horizontal=np.abs(np.diff(gray,axis=0,prepend=gray[:1]))>18
 vertical=np.abs(np.diff(gray,axis=1,prepend=gray[:,:1]))>18
 candidates=[]
 for size in (83,85,87):
  for y in range(7,17):
   top=mask[y:y+5].max(0);bottom=mask[y+size-5:y+size].max(0)
   left=mask[y+8:y+size-8].mean(0)
   n=mask.shape[1]-size+1
   def avg(a):
    p=np.r_[0,np.cumsum(a)]
    return (p[size-5:size-5+n]-p[5:5+n])/(size-10)
   h=np.minimum(avg(top),avg(bottom))
   v=np.lib.stride_tricks.sliding_window_view(left,5).max(1)
   v=np.minimum(v[:n],v[size-5:size-5+n])
   eh=np.minimum(avg(horizontal[y:y+5].max(0)),avg(horizontal[y+size-5:y+size].max(0)))
   ev=np.lib.stride_tricks.sliding_window_view(vertical[y+8:y+size-8].mean(0),5).max(1)
   ev=np.minimum(ev[:n],ev[size-5:size-5+n])
   for x in np.flatnonzero(((h>=.40)&(v>=.38))|((eh>=.75)&(ev>=.70))):
    candidates.append((float(max(h[x]+v[x],eh[x]+ev[x])),int(x)+300,y,size))
 chosen=[]
 for _,x,y,size in sorted(candidates,reverse=True):
  if all(abs(x-q[0])>65 for q in chosen) and valid_slot(frame[y:y+size,x:x+size]):chosen.append((x,y,size))
 return sorted(chosen)[:4]

def artwork_scores(roi,T,M,idx):
 best=np.zeros(len(idx),dtype=np.float32)
 weights=M[idx]**2;den=np.maximum(weights.sum((1,2)),1)
 ref=T[idx]
 gray=ref.mean(3)
 gx=np.diff(gray,axis=2);gy=np.diff(gray,axis=1)
 wx=np.maximum(weights[:,:,1:],weights[:,:,:-1])
 wy=np.maximum(weights[:,1:,:],weights[:,:-1,:])
 # Emphasize differences in internal edges and silhouette, not just RGB.
 ex=np.maximum((np.abs(gx)*wx).sum((1,2)),.1)
 ey=np.maximum((np.abs(gy)*wy).sum((1,2)),.1)
 for frac in (.36,.42,.48,.54,.60,.66,.72):
  side=round(roi.shape[0]*frac)
  for dx in (-6,-3,0,3,6):
   for dy in (-6,-3,0,3,6):
    x=(roi.shape[1]-side)//2+dx;y=(roi.shape[0]-side)//2+dy
    q=cv2.resize(roi[y:y+side,x:x+side],(32,32)).astype(np.float32)/255
    err=(np.abs(ref-q).mean(3)*weights).sum((1,2))/den
    qg=q.mean(2)
    dxerr=(np.abs(gx-np.diff(qg,axis=1))*wx).sum((1,2))/ex
    dyerr=(np.abs(gy-np.diff(qg,axis=0))*wy).sum((1,2))/ey
    shape=np.clip(1-(dxerr+dyerr)/2,0,1)
    best=np.maximum(best,1-err if len(idx)==1 else (1-err)-.08*(1-shape))
 return best

def sage_color_scores(roi,T,M,idx):
 # Compare saturated foreground hue distributions in the upper crystal.
 def hist(im,mask):
  hsv=cv2.cvtColor(np.clip(im*255,0,255).astype(np.uint8),cv2.COLOR_BGR2HSV)
  h,s,v=cv2.split(hsv)
  w=mask*(s>=95)*(v>=65)
  w[19:]=0
  bins=np.bincount((h//10).ravel(),weights=w.ravel(),minlength=18)
  if bins.sum()<8:return None
  bins=(bins+0.35*np.roll(bins,1)+0.35*np.roll(bins,-1))
  return bins/bins.sum()
 refs=[hist(T[i],M[i]) for i in idx]
 best=np.zeros(len(idx))
 for frac in (.42,.48,.54,.60,.66):
  side=round(roi.shape[0]*frac)
  for dx in (-3,0,3):
   for dy in (-3,0,3):
    x=(roi.shape[1]-side)//2+dx;y=(roi.shape[0]-side)//2+dy
    q=cv2.resize(roi[y:y+side,x:x+side],(32,32)).astype(np.float32)/255
    for j,i in enumerate(idx):
     a=hist(q,M[i])
     if a is not None and refs[j] is not None:
      best[j]=max(best[j],float(np.minimum(a,refs[j]).sum()))
 return best

def match_artwork(icons,T,M,idx):
 best=0.;icon_id='';margin=0.;winner=None
 if not idx:return best,icon_id,margin,winner
 key=tuple(idx)
 for icon,crop in icons:
  if icon['claimed']:continue
  # Deferred candidates own a reference to the original immutable crop. Cache only current crops.
  if crop is icon['crop']:
   cache=icon.setdefault('scores',{})
   if key not in cache:cache[key]=artwork_scores(crop,T,M,idx)
   scores=cache[key]
  else:scores=artwork_scores(crop,T,M,idx)
  order=np.argsort(scores)[::-1];score=float(scores[order[0]])
  if score>best:
   best=score;icon_id=icon['id'];winner=idx[order[0]]
   margin=score-float(scores[order[1]]) if len(order)>1 else 1.
 return best,icon_id,margin,winner

def settle_deferred(deferred,icons,T,M):
 # Replay the complete sequence, including expired candidates that could affect later claims.
 for idx,candidates in deferred:
  best,iid,margin,_=match_artwork(candidates,T,M,idx)
  if best>=.90 and margin>=.06:
   for icon,_ in candidates:
    if icon['id']==iid:icon['claimed']=True;break
 deferred.clear()

class IconTracker:
 def __init__(self):
  self.active=[];self.history=[];self.seq=0;self.last=-100;self.slot_image=None;self.slot_boxes=[]
 def observe(self,frame,t):
  current=[]
  slot_image=frame[:105,300:725]
  if self.slot_image is None or not np.array_equal(slot_image,self.slot_image):
   self.slot_boxes=detect_slots(frame);self.slot_image=slot_image.copy()
  for x,y,size in self.slot_boxes:
   roi=frame[y:y+size,x:x+size].copy()
   if roi.size:
    center=roi[size//4:3*size//4,size//4:3*size//4]
    current.append((roi,cv2.resize(center,(9,9)).astype(np.float32)))
  if t-self.last>1.0:self.active=[]
  if current:
   self.last=t;match=None
   for k in range(min(len(current),len(self.active)),0,-1):
    for i in range(len(current)-k+1):
     for j in range(len(self.active)-k+1):
      if all(np.abs(current[i+n][1]-self.active[j+n]['pixels']).mean()<21 for n in range(k)):
       match=(i,j,k);break
     if match:break
    if match:break
   new=[];matched_ids=set()
   for i,(roi,pixels) in enumerate(current):
    if match and match[0]<=i<match[0]+match[2]:
     q=self.active[match[1]+i-match[0]];matched_ids.add(q['id']);q['last']=t;q['observations']=q.get('observations',1)+1
     if np.abs(pixels-q['pixels']).mean()>3:
      q['crop']=roi;q['pixels']=pixels;q.pop('scores',None)
    else:
     reserved={v['id'] for v in self.active[match[1]:match[1]+match[2]]} if match else set()
     alternatives=[v for v in self.history if t-v['last']<=1.0 and v['id'] not in matched_ids|reserved and np.abs(pixels-v['pixels']).mean()<15]
     if len(alternatives)==1:
      q=alternatives[0];matched_ids.add(q['id']);q['last']=t;q['observations']=q.get('observations',1)+1
      if np.abs(pixels-q['pixels']).mean()>3:q['crop']=roi;q['pixels']=pixels;q.pop('scores',None)
     else:
      self.seq+=1;q=dict(id=self.seq,crop=roi,pixels=pixels,last=t,claimed=False,observations=1);self.history.append(q)
    matched_ids.add(q['id']);new.append(q)
   self.active=new
  self.history=[q for q in self.history if t-q['last']<=10][-24:]
  return self.history

def capture_rect(raw_shape,width,height,capture_height,bounds=None):
 # Return client left/top and exact copied size, or reject unknown geometry.
 rh,rw=raw_shape[:2]
 if (rh,rw)==(height,width):x=y=0
 elif bounds is not None:
  bw,bh,x,y=bounds
  if abs(rw-bw)>2 or abs(rh-bh)>2:return None
 else:return None
 if x<0 or y<0 or x+width>rw or y+height>rh:return None
 return x,y,width,capture_height

def copy_capture(raw,spec):
 raw=np.asarray(raw);shape=raw.shape[:2]
 region=capture_rect(shape,*spec) if spec is not None else None
 if region is None:return shape,None,raw.copy()
 x,y,w,h=region
 return shape,region,raw[y:y+h,x:x+w,:3].copy()

def normalize_capture(im,width,height,profile,frame):
 frame.fill(0)
 if profile=="native":
  frame[:200,:460]=im[:200,:460]
  center=width//2-512
  frame[:105,300:725]=im[:105,center+300:center+725]
 else:
  h=min(768,round(im.shape[0]*768/height))
  resized=cv2.resize(im,(1024,h),dst=frame[:h])
  if not np.shares_memory(resized,frame):frame[:h]=resized
 return frame

def capture_package_state(query):
 # Report package identity only. Do not log package names or infer user consent.
 import ctypes
 size=ctypes.c_uint32()
 result=query(ctypes.byref(size),None)
 if result==15700:return "unpackaged"  # APPMODEL_ERROR_NO_PACKAGE
 if result==122:return "packaged"     # ERROR_INSUFFICIENT_BUFFER
 return "unknown"

class LiveCapture:
 def __init__(self,target=None):
  self.target=target
  self.capture_error=False
  import ctypes, mss, psutil
  from ctypes import wintypes
  self.u=ctypes.windll.user32;self.ct=ctypes;self.wt=wintypes
  try:self.u.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
  except Exception:pass
  self.u.GetForegroundWindow.restype=wintypes.HWND
  self.u.IsIconic.argtypes=[wintypes.HWND]
  self.u.IsWindow.argtypes=[wintypes.HWND]
  ctypes.windll.dwmapi.DwmGetWindowAttribute.argtypes=[wintypes.HWND,wintypes.DWORD,ctypes.c_void_p,wintypes.DWORD]
  self.u.GetWindowTextW.argtypes=[wintypes.HWND,wintypes.LPWSTR,ctypes.c_int]
  self.u.GetClientRect.argtypes=[wintypes.HWND,ctypes.POINTER(wintypes.RECT)]
  self.u.ClientToScreen.argtypes=[wintypes.HWND,ctypes.POINTER(wintypes.POINT)]
  self.mode=os.environ.get("CEX_CAPTURE","wgc").lower()
  build=sys.getwindowsversion().build
  self.borderless=build>=20348
  if self.mode=="wgc":
   try:package=capture_package_state(ctypes.windll.kernel32.GetCurrentPackageFullName)
   except Exception:package="unknown"
   print("WGC diagnostics: build=",build,"package=",package,"border setting supported by build=",self.borderless,flush=True)
  self.prefer_wgc=self.mode=="wgc";self.retry_at=0;self.started_capture=0
  self.publish_mode()
  self.sct=getattr(mss,"MSS",mss.mss)() if self.mode=="mss" else None
  self.control=None;self.capture=None;self.capture_hwnd=None;self.latest=None;self.closed=False;self.last_stamp=0
  self.crop_spec=None;self.crop_enabled=os.environ.get('CEX_WGC_ROI','1')!='0';self.capture_generation=0
  self.normalized_frame=np.zeros((768,1024,3),np.uint8)
  self.proc=psutil.Process();self.proc.cpu_percent(None)
  self.cores=psutil.cpu_count() or 1;self.samples=collections.deque(maxlen=3600);self.start=time.perf_counter()
  self.next=self.start;self.last_report=self.start;self.elapsed=0;self.frames=0;self.skipped=0
  self.costs=collections.deque(maxlen=3600);self.last_sample=self.start;self.frame_start=self.start
  print("Focus Gersang. Existing visible messages may be counted. Ctrl+C in console to stop; switching away pauses capture.",flush=True)
 def publish_mode(self):
  if self.target is not None:
   try:(self.target.parent/"capture_mode.txt").write_text(self.mode.upper(),encoding="utf-8")
   except OSError:pass
 def start_window(self,hwnd):
  try:self._start_window(hwnd)
  except Exception as exc:
   if not self.borderless:raise
   self.retry_default_border(hwnd,"start rejected: "+type(exc).__name__)
 def retry_default_border(self,hwnd,reason):
  # Stay on WGC for background OCR. Do not loop on unsupported systems.
  self.borderless=False
  print("Retrying WGC with system border:",reason,flush=True)
  self._start_window(hwnd)
 def _start_window(self,hwnd):
  self.capture_generation+=1;generation=self.capture_generation
  self.crop_spec=None
  if self.control is not None:
   try:self.control.stop()
   except Exception:pass
  self.control=self.capture=None
  self.latest=None;self.closed=False;self.capture_hwnd=None;self.last_stamp=0
  from windows_capture import WindowsCapture
  # Only explicit HWND APIs; never ambiguous title matching.
  import inspect
  params=inspect.signature(WindowsCapture).parameters
  key=next((k for k in ('window_hwnd','window_handle','hwnd') if k in params),None)
  if key is None:raise RuntimeError("WGC HWND API unavailable")
  capture=WindowsCapture(cursor_capture=False,draw_border=False if self.borderless else None,**{key:hwnd})
  self.started_capture=time.monotonic()
  @capture.event
  def on_frame_arrived(frame,capture_control):
   if generation!=self.capture_generation:return
   stamp=time.monotonic()
   shape,region,owned=copy_capture(frame.frame_buffer,self.crop_spec if self.crop_enabled else None)
   if generation==self.capture_generation:self.latest=(stamp,shape,region,owned)
  @capture.event
  def on_closed():
   if generation==self.capture_generation:self.closed=True
  self.capture=capture
  self.control=capture.start_free_threaded()
  self.capture_hwnd=hwnd;self.publish_mode()
  print("Capture started: WGC HWND",hwnd,"borderless requested:",self.borderless,flush=True)
 def suspend(self):
  # No capture callbacks or retained frame while minimized or waiting to reconnect.
  if self.control is not None:
   self.capture_generation+=1
   try:self.control.stop()
   except Exception:pass
  self.control=self.capture=self.capture_hwnd=self.latest=self.crop_spec=None
  self.skipped+=1
  self.next=time.perf_counter()+.25
  return False,None
 def grab(self):
  now=time.perf_counter()
  if self.next>now:time.sleep(self.next-now)
  self.frame_start=time.perf_counter();self.elapsed=self.frame_start-self.start
  self.next=self.frame_start+1/15
  return True
 def retrieve(self):
  u=self.u;c=self.ct;w=self.wt
  if self.target is not None:
   try:hwnd=int(self.target.read_text(encoding="utf-8-sig").strip())
   except (OSError,ValueError):hwnd=0
   if not hwnd:return self.suspend()
  else:hwnd=u.GetForegroundWindow()
  if not u.IsWindow(hwnd) or u.IsIconic(hwnd):return self.suspend()
  if self.mode=="mss" and self.prefer_wgc and time.monotonic()>=self.retry_at:
   self.mode="wgc";self.capture_hwnd=None;self.capture_error=False
  if self.mode=="mss" and hwnd!=u.GetForegroundWindow():self.skipped+=1;return False,None
  title=c.create_unicode_buffer(512);u.GetWindowTextW(hwnd,title,512)
  if 'gersang' not in title.value.lower() and '거상' not in title.value:
   self.skipped+=1;self.sample();return False,None
  rect=w.RECT();pt=w.POINT(0,0)
  if not u.GetClientRect(hwnd,c.byref(rect)) or not u.ClientToScreen(hwnd,c.byref(pt)):
   self.skipped+=1;return False,None
  width,height=rect.right,rect.bottom
  if width<400 or height<300:self.skipped+=1;return False,None
  profile="scaled"
  if self.target is not None and (width,height)!=(1024,768):
   try:
    if (self.target.parent/"layout.txt").read_text(encoding="utf-8").strip()==f"{width}x{height} native" and width>=1024 and height>=200:profile="native"
   except OSError:pass
  geometry=(width,height,profile)
  if getattr(self,"last_geometry",None)!=geometry:
   self.last_geometry=geometry;print(f"Capture geometry: {width}x{height} layout={profile}",flush=True)
  capture_height=min(height,max(200 if profile=="native" else 0,int(np.ceil(height*200/768))+2))
  try:
   if self.mode=="mss":
    if hwnd!=u.GetForegroundWindow():self.skipped+=1;return False,None
    im=np.asarray(self.sct.grab(dict(left=pt.x,top=pt.y,width=width,height=capture_height)))[:,:,:3]
   else:
    if self.capture_hwnd==hwnd and self.closed and self.borderless:
     self.retry_default_border(hwnd,"session closed")
    elif self.capture_hwnd!=hwnd or self.closed:
     self.start_window(hwnd)
    latest=self.latest
    raw_shape=latest[1] if latest is not None else None
    bounds_info=None
    # Re-evaluate the original DWM client offset before using a callback crop.
    if raw_shape is not None and raw_shape!=(height,width):
     bounds=w.RECT()
     hr=c.windll.dwmapi.DwmGetWindowAttribute(hwnd,9,c.byref(bounds),c.sizeof(bounds))
     if hr==0:bounds_info=(bounds.right-bounds.left,bounds.bottom-bounds.top,pt.x-bounds.left,pt.y-bounds.top)
    self.crop_spec=(width,height,capture_height,bounds_info)
    if time.monotonic()-(latest[0] if latest else self.started_capture)>5:
     if self.borderless:
      self.retry_default_border(hwnd,"frame timeout")
      self.skipped+=1;return False,None
     raise RuntimeError("WGC frame timeout")
    if latest is None or latest[0]<=self.last_stamp or time.monotonic()-latest[0]>1:
     self.skipped+=1;return False,None
    self.last_stamp=latest[0]
    if self.sct is not None:self.sct.close();self.sct=None;self.publish_mode()
    elif self.capture_error:self.capture_error=False
    region=capture_rect(raw_shape,*self.crop_spec)
    if region is None:
     self.skipped+=1;return False,None
    x,y,rw,rh=region
    if latest[2] is not None:
     # Resize, DPI change, window movement: do not consume a stale crop.
     if latest[2]!=region:
      self.skipped+=1;return False,None
     im=latest[3]
    else:im=latest[3][y:y+rh,x:x+rw,:3]
   if not np.any(im):
    self.skipped+=1;return False,None
  except Exception as exc:
   if not getattr(self,"capture_error",False):
    print("Capture error:",repr(exc),flush=True)
    if self.target is not None:
     try:(self.target.parent/"capture_error.txt").write_text(str(exc),encoding="utf-8")
     except OSError:pass
    self.capture_error=True
   if self.mode=="wgc":
    try:
     if self.control is not None:self.control.stop()
    except Exception:pass
    self.capture_generation+=1;self.crop_spec=None;self.control=None;self.capture=None;self.latest=None
    try:
     import mss
     self.sct=self.sct or getattr(mss,"MSS",mss.mss)();self.mode="mss";self.capture_hwnd=hwnd;self.retry_at=time.monotonic()+30;self.publish_mode()
     print("Capture fallback: MSS (main client foreground only)",flush=True)
    except Exception as fallback_exc:
     print("MSS initialization failed:",repr(fallback_exc),flush=True)
   self.skipped+=1;return False,None
  frame=normalize_capture(im,width,height,profile,self.normalized_frame)
  self.frames+=1;return True,frame
 def sample(self):
  now=time.perf_counter()
  if now-self.last_sample>=1:
   self.samples.append((self.proc.cpu_percent(None)/self.cores,self.proc.memory_info().rss/1048576))
   self.last_sample=now
 def report(self,total,events):
  now=time.perf_counter();self.costs.append((now-self.frame_start)*1000);self.sample()
  if now-self.last_report>=5:
   self.last_report=now
   cpu,ram=self.samples[-1] if self.samples else (0,0)
   print(f'LIVE {self.elapsed:.0f}s | total {total:,} | hourly {total*3600/max(self.elapsed,1):,.0f} | events {events} | CPU {cpu:.1f}% | RAM {ram:.0f} MB',flush=True)
 def release(self):
  self.sample()
  if self.sct is not None:self.sct.close()
  if self.control is not None:
   try:self.control.stop()
   except Exception:pass
 def metrics(self):
  return dict(mode='live',captured_frames=self.frames,skipped_frames=self.skipped,cpu_avg_percent=float(np.mean([x[0] for x in self.samples])) if self.samples else None,cpu_max_percent=max((x[0] for x in self.samples),default=None),ram_avg_mb=float(np.mean([x[1] for x in self.samples])) if self.samples else None,ram_max_mb=max((x[1] for x in self.samples),default=None),frame_processing_avg_ms=float(np.mean(self.costs)) if self.costs else None,frame_processing_max_ms=max(self.costs,default=None),resource_samples=len(self.samples))

class BufferedCapture:
 def __init__(self,target):
  self.q=queue.Queue(maxsize=45);self.stop=threading.Event();self.ready=threading.Event()
  self.error=None;self.cap=None;self.elapsed=0;self.output_frame=np.zeros((768,1024,3),np.uint8)
  self.thread=threading.Thread(target=self.run,args=(target,),daemon=True);self.thread.start()
  if not self.ready.wait(20):raise RuntimeError("Capture startup timeout")
  if self.error:raise self.error
 def run(self,target):
  try:
   self.cap=LiveCapture(target);self.ready.set()
   while not self.stop.is_set():
    self.cap.grab();ok,frame=self.cap.retrieve()
    if ok:
     while self.q.full():
      try:self.q.get_nowait()
      except queue.Empty:break
     self.q.put_nowait((self.cap.elapsed,time.time(),frame[:200].copy()))
  except Exception as exc:self.error=exc
  finally:
   self.ready.set()
   if self.cap:self.cap.release()
 def grab(self):
  if self.error:raise self.error
  try:self.elapsed,self.frame_wall,self.frame=self.q.get(timeout=.2)
  except queue.Empty:self.elapsed=time.perf_counter()-self.cap.start;self.frame=None
  return True
 def retrieve(self):
  if self.frame is None:return False,None
  self.output_frame[:200]=self.frame
  return True,self.output_frame
 def report(self,*args):self.cap.report(*args)
 def metrics(self):return self.cap.metrics()
 def release(self):self.stop.set();self.thread.join(3)
 def __getattr__(self,name):return getattr(self.cap,name)

def recognize_row(reader,im,names,families,return_image=False):
 text=reader.read(im);keys=[reader.last_key]
 parsed=messages(text)
 if parsed and all(resolve(raw,names,families)[1] in ('exact','excluded_notice') and verb=='획득' for raw,qty,verb in parsed):
  return (text,keys[0]) if return_image else text
 variants=[cv2.threshold(im,0,255,cv2.THRESH_BINARY+cv2.THRESH_OTSU)[1],
           reader.clahe.apply(im),
           cv2.adaptiveThreshold(im,255,cv2.ADAPTIVE_THRESH_GAUSSIAN_C,cv2.THRESH_BINARY,11,5)]
 candidates=[text]
 for v in variants:
  candidates.append(reader.read(v));keys.append(reader.last_key)
 def quality(txt):
  return sum({'exact':5,'excluded_notice':5,'attribute':3,'fuzzy':2}.get(resolve(raw,names,families)[1],0)+(verb=='획득') for raw,qty,verb in messages(txt))
 best=max(candidates,key=lambda txt:(quality(txt),candidates.count(txt)))
 return (best,keys[candidates.index(best)]) if return_image else best


HANJA_LABELS=('土','水','火','雷','風','OTHER')
HANJA_PICKUP=re.compile(r'\[([^\[\]()]+)\(([^()\[\]])\)\]\s*\d{1,4}\s*[개매게]\s*를\s*(?:획득|확득|획특|획독)')
class HanjaV3:
 def __init__(self):
  self.net=None;self.disabled=False;self.cache=collections.OrderedDict()
 def classify(self,raw,a,b):
  if self.disabled:return None
  try:
   if self.net is None:self.net=cv2.dnn.readNetFromONNX(str(P/'hanja_v3.onnx'))
   center=(a+b)/2;side=max(raw.shape[0],b-a+4);scores=[]
   for dx in (-1,0,1):
    l=int(center-side/2+dx);r=int(center+side/2+dx)
    if l<0 or r>raw.shape[1]:return None
    patch=raw[:,l:r]
    if min(patch.shape[:2])<5:return None
    self.net.setInput(cv2.dnn.blobFromImage(patch,1/255.,(32,32),swapRB=False))
    z=self.net.forward().reshape(-1)
    if len(z)!=6 or not np.isfinite(z).all():return None
    prob=np.exp(z-z.max());scores.append(prob/prob.sum())
   scores=np.array(scores);k=int(scores.mean(0).argmax())
   if k!=5 and float(scores[:,k].min())>=.95 and np.all(scores.argmax(1)==k):return HANJA_LABELS[k]
  except Exception as exc:
   self.disabled=True;print('Hanja V3 disabled:',repr(exc),flush=True)
  return None
 def recover(self,reader,text,key,raw,names,families):
  # Only a localized, invalid single-character suffix in a complete pickup message.
  matches=[m for m in HANJA_PICKUP.finditer(text) if m[2] not in HANJA_LABELS[:5]]
  if not matches:return {}
  if key is None:return {}
  entry=reader.spans.get(key)
  if entry is None or entry[0]!=text:return {}
  spans=entry[1];result={};raw_digest=hashlib.sha256(raw.tobytes()).digest()
  for m in matches:
   original=norm(m[1]+'('+m[2]+')');rows,kind=resolve(original,names,families)
   if kind!='attribute' or m.start(2)>=len(spans):continue
   a,b=spans[m.start(2)];a*=raw.shape[1];b*=raw.shape[1]
   ck=(raw_digest,raw.shape,a,b)
   if ck not in self.cache:
    self.cache[ck]=self.classify(raw,a,b)
    if len(self.cache)>512:self.cache.popitem(last=False)
   label=self.cache[ck]
   if label is None:continue
   eligible=[r for r in rows if (suffix:=ELEMENT_SUFFIX.fullmatch(norm(r['name']))) and suffix[2]==label]
   if len(eligible)==1:result[original]=eligible[0]['name']
  return result

EQUIPMENT_CATEGORIES=frozenset(('무기','방어구','장신구'))

def equipment_rows(rows):
 return bool(rows) and all(r.get("category") in EQUIPMENT_CATEGORIES for r in rows)

def pickup_quantity(rows,qty):
 # Only normalize one pickup, never a session total or an ambiguous mixed match.
 return 1 if qty>1 and equipment_rows(rows) else qty

def retry_pickup(reader,im,names,families):
 # Independent preprocessing, never invent quantity or elemental suffix.
 enlarged=cv2.resize(im,None,fx=2,fy=2,interpolation=cv2.INTER_CUBIC)
 sharp=cv2.addWeighted(enlarged,1.7,cv2.GaussianBlur(enlarged,(3,3),0),-.7,0)
 votes=set()
 for v in (sharp,cv2.threshold(enlarged,0,255,cv2.THRESH_BINARY+cv2.THRESH_OTSU)[1]):
  parsed=messages(reader.read(v))
  if len(parsed)!=1:continue
  raw,qty,verb=parsed[0];rows,kind=resolve(raw,names,families)
  if verb=='획득' and kind=='exact' and len(rows)==1:votes.add((rows[0]['name'],pickup_quantity(rows,qty)))
 return votes

def row_signature(im):
 return cv2.resize(im,(128,16),interpolation=cv2.INTER_AREA).astype(np.float32)

def included_record(r):
 return r[3] in ('trial_counted','unpriced') or (r[3]=='review' and r[1]=='현자의원석 (미확정)')

def archive_records(records,active_ids,t,sums,quantities,writer):
 # Reviews may change while tracked; visual recovery checks a nearby 5s window.
 for rid,r in list(records.items()):
  if rid in active_ids or t-max(r[0],r[9])<=10:continue
  if included_record(r):
   sums[r[1]]+=r[4];quantities[r[1]]+=r[2]
  writer.writerow(r);del records[rid]

def filter_restart_rows(current,visible,restart_rows,last_visible,was_paused,paused,gap,crossed):
 if gap or (was_paused and not paused) or crossed:restart_rows.update(last_visible)
 if paused:restart_rows.update(visible)
 restart_rows.intersection_update(visible)
 return [r for r in current if (r[0],r[1]) not in restart_rows]

def publish_snapshot(out,payload):
 # Windows can deny replacement briefly while another program has the file open.
 tmp=out/'live.tmp'
 try:
  tmp.write_text(payload,encoding='utf-8')
  os.replace(tmp,out/'live.json')
  return True
 except PermissionError:
  return False

def main():
 cv2.setNumThreads(1)
 p=argparse.ArgumentParser();p.add_argument('video',nargs='?');p.add_argument('--live',action='store_true');p.add_argument('--output',default='results_v19');p.add_argument('--limit',type=float,default=0);p.add_argument('--no-ocr',action='store_true');p.add_argument('--bridge',action='store_true');a=p.parse_args()
 out=pathlib.Path(a.output);out.mkdir(exist_ok=True,parents=True)
 stop_file=out/'stop.txt' if a.live and a.bridge else None
 if stop_file and stop_file.exists():return
 diagnostics=not a.live or os.environ.get('CEX_DIAGNOSTICS','0')=='1'
 legacy_sage_color=os.environ.get('CEX_LEGACY_SAGE_COLOR','0')=='1'
 started=time.perf_counter();reader=None if a.no_ocr else Reader();names=database();families=element_families(names);T,M,G=load(names.db_rows);tracker=IconTracker();hanja=HanjaV3();tracks=[];next_id=0
 lookup=collections.defaultdict(list)
 for i,group in enumerate(G):
  for item in group:lookup[norm(item['name'])].append(i)
 if a.live:
  import ctypes
  ctypes.windll.user32.SetProcessDPIAware()
  cap=BufferedCapture(out/"target.txt" if a.bridge else None)
  fps=15.
 else:
  if not a.video:p.error('video path or --live required')
  cap=cv2.VideoCapture(a.video);fps=cap.get(cv2.CAP_PROP_FPS)
 if fps<=0:raise RuntimeError('Cannot open video')
 step=max(1,round(fps/15));n=0;total=0;counts=collections.Counter();events=0;row_count=0;t=0;records={};retries=0;recovered=0;excluded=collections.Counter()
 attribute_memory={};attribute_inferred=0;attribute_unresolved=0;attribute_backfilled=0
 baseline={}; restart_rows=set();last_frame_t=None;last_visible=set();was_paused=True
 def pause_state():
  if not a.bridge:return False,0
  try:
   p=out/"pause.txt";before=p.stat().st_mtime_ns;v=p.read_text(encoding="utf-8-sig").strip();after=p.stat().st_mtime_ns
   return v!="0" or before!=after,after/1e9
  except OSError:return True,time.time()
 if a.bridge and (out/'live.json').exists():
  state=json.loads((out/'live.json').read_text(encoding='utf-8'))
  baseline={r['name']:r for r in state['items']};total=state['total']
  restart_rows={tuple(r) for r in state.get('visible',[])}
 diag=out/'diagnostics'
 if diagnostics:diag.mkdir(exist_ok=True)
 saved=set();pending={};finished=set();last_payload=None;pending_payload=None;last_heartbeat=-100;records_revision=0;aggregate_revision=-1;aggregate_items=[];visual=[];visual_id=0;retry_budget_at=-100
 deferred=[];paused_crop=None;paused_current=None
 archived_sums=collections.Counter({k:v['subtotal'] for k,v in baseline.items()})
 archived_quantities=collections.Counter({k:v['quantity'] for k,v in baseline.items()})
 def snapshot(key,img):
  if diagnostics and key not in saved and len(saved)<300 and (key.startswith('review_') or len(saved)<240):
   ok,buf=cv2.imencode('.png',img)
   if ok:buf.tofile(str(diag/(key+'.png')));saved.add(key)
 with open(out/'ocr_scans.csv' if diagnostics else os.devnull,'w',encoding='utf-8-sig',newline='') as f,open(out/'events.csv','w',encoding='utf-8-sig',newline='') as e:
  w=csv.writer(f);w.writerow(['seconds','y','text']);ew=csv.writer(e);ew.writerow(['seconds','name','quantity','status','subtotal','row_id','icon_id','icon_score','icon_margin','last_verification_seconds','raw_name','resolution_kind']);f.flush();e.flush();print("OCR scan loop ready",flush=True)
  try:
   while cap.grab():
    if pending_payload is not None and publish_snapshot(out,pending_payload):
     last_payload=pending_payload;pending_payload=None
    if stop_file and stop_file.exists():break
    n+=1
    if a.bridge and time.monotonic()-last_heartbeat>=1:(out/"heartbeat.txt").touch();last_heartbeat=time.monotonic()
    t=cap.elapsed if a.live else n/fps
    if a.limit and t>a.limit:break
    if n%step:continue
    ok,frame=cap.retrieve()
    if not ok:
     if a.live:
      if n%60==0:print(f"Waiting for capture: frames={cap.frames}, skipped={cap.skipped}, target={cap.capture_hwnd}",flush=True)
      continue
     break
    frame=frame if frame.shape[:2]==(768,1024) else cv2.resize(frame,(1024,768));crop=frame[66:200,:460];current=[];observed=[]
    starting_paused,starting_stamp=pause_state()
    if a.bridge and a.live and cap.frame_wall<starting_stamp:starting_paused=True
    icons=tracker.observe(frame,t)
    if diagnostics and not starting_paused:
     for icon in icons:
      if not icon['claimed'] and icon['id'] not in pending and icon['id'] not in finished and icon.get('observations',0)>=3:pending[icon['id']]=(t,icon['crop'].copy(),frame[7:105,300:725].copy())
    if starting_paused and paused_crop is not None and np.array_equal(crop,paused_crop):
     current=list(paused_current)
    else:
     complete=True
     for y,im,raw_image in lines(crop,include_raw=True):
      row_count+=1
      if not a.live and row_count<=100:cv2.imencode('.png',im)[1].tofile(str(out/f'row_{row_count:04d}.png'))
      if reader is None:continue
      try:
       text,key=recognize_row(reader,im,names,families,return_image=True)
       restored=hanja.recover(reader,text,key,raw_image,names,families)
       if diagnostics:w.writerow([round(t,2),y,text])
      except Exception:
       complete=False;traceback.print_exc();continue
      parsed=messages(text)
      # 'im' is an owned row array, never a view of a reused capture or model-input buffer.
      observed.append((y,im,parsed))
      for raw,qty,verb in parsed:
       rows,kind=resolve(raw,names,families);name=rows[0]['name'] if rows and kind!='attribute' else raw
       if kind=='excluded_notice':name=re.sub(r'\(?(?:거래[불물]가|어래불가)(?:\)|키|기)?$', '', norm(raw))+'(거래불가)'
       current.append((name,pickup_quantity(rows,qty),kind,verb,value(rows),y,rows,raw,restored.get(norm(raw)),qty))
     if starting_paused and complete and not diagnostics:
      paused_crop=crop.copy();paused_current=list(current)
     else:paused_crop=None;paused_current=None
    visible={(name,qty) for name,qty,*_ in current}
    paused,changed=pause_state()
    if a.bridge and a.live and cap.frame_wall<changed:paused=True
    gap=last_frame_t is not None and t-last_frame_t>2.5
    if gap:print("Capture gap:",round(t-last_frame_t,2),"seconds",flush=True)
    crossed=a.bridge and a.live and not paused and last_frame_t is not None and changed>cap.frame_wall-(t-last_frame_t)
    current=filter_restart_rows(current,visible,restart_rows,last_visible,was_paused,paused,gap,crossed)
    last_visible=visible;last_frame_t=t;was_paused=paused
    if paused:
     tracks=[];pending.clear();visual=[]
    if not paused:paused_crop=None;paused_current=None
    if not paused and reader is not None:
     seen_visual=set()
     for y,im,parsed in observed:
      sig=row_signature(im)
      candidates=[v for v in visual if v['id'] not in seen_visual and t-v['last']<=.45 and abs(v['y']-y)<=24 and abs(v['width']-im.shape[1])<=12 and float(np.mean(np.abs(v['sig']-sig)))<=13]
      v=min(candidates,key=lambda v:float(np.mean(np.abs(v['sig']-sig))),default=None)
      if v is None:
       visual_id+=1;v=dict(id=visual_id,y=y,last=t,sig=sig,width=im.shape[1],samples=[],blocked=False);visual.append(v)
      seen_visual.add(v['id']);v.update(y=y,last=t,sig=sig,width=im.shape[1])
      # Any parsed message is handled by the existing event pipeline.
      if parsed:v['blocked']=True
      elif not v['blocked'] and len(v['samples'])<3:
       digest=hashlib.sha256(im.tobytes()).digest()
       if all(digest!=x[0] for x in v['samples']):v['samples'].append((digest,im.copy()))
     # Only recover disappeared, never-parsed rows with independent frame agreement.
     for v in list(visual):
      if t-v['last']<=.45:continue
      if v['blocked'] or len(v['samples'])<2 or t-v['last']>4:
       visual.remove(v);continue
      if t-retry_budget_at<.5:continue
      retry_budget_at=t;visual.remove(v)
      snapshot('review_visual_'+str(v['id']),v['samples'][0][1])
      votes=collections.Counter()
      try:
       for _,im in v['samples']:
        for vote in retry_pickup(reader,im,names,families):votes[vote]+=1
      except Exception:
       traceback.print_exc();continue
      if len(votes)!=1:continue
      (name,qty),hits=next(iter(votes.items()))
      if hits<2 or (name,qty) in restart_rows or (name,qty) in visible:continue
      # Prefer a missed count over duplicating a nearby existing event.
      if any(r[1]==name and r[2]==qty and abs(r[0]-v['last'])<=5 for r in records.values()):continue
      now_paused,stamp=pause_state()
      if now_paused or (a.bridge and a.live and cap.frame_wall<stamp):continue
      rows,kind=resolve(name,names,families);price=value(rows)
      if kind!='exact' or len(rows)!=1:continue
      status='trial_counted' if price else 'unpriced'
      if not price and not rows[0].get('include_profit'):continue
      next_id+=1;events+=1;recovered+=1;subtotal=qty*price
      records[next_id]=[round(v['last'],2),name,qty,status,subtotal,next_id,'',0.,0.,round(t,2),name,'frame_recovered'];records_revision+=1
      if subtotal:total+=subtotal;counts[name]+=qty
     visual=visual[-80:]
    # A corrupt equipment quantity may reappear after normal tracking expires.
    recent_equipment=[q for q in tracks if q.get('equipment') and 2.5<t-q['last']<=5]
    tracks=[q for q in tracks if t-q['last']<=2.5]
    live_icon_ids={q['id'] for q in icons}
    if deferred and not any(icon['id'] in live_icon_ids and not icon['claimed'] for _,candidates in deferred for icon,_ in candidates):deferred.clear()
    elif len(deferred)>=64:settle_deferred(deferred,icons,T,M)
    used=set()
    for name,qty,kind,verb,price,y,rows,raw,hanja_name,ocr_qty in current:
     candidates=[q for q in tracks if q['id'] not in used and (q['name']==name or ((kind=='attribute' or q.get('kind')=='attribute') and family_key_for(q['name'])==family_key_for(name))) and q['qty']==qty]
     if not candidates and ocr_qty!=qty and kind=='exact':
      # Prefer an active track. Only extend a matching row for impossible quantities.
      stale=next((q for q in recent_equipment if q['name']==name and abs(q['y']-y)<=5),None)
      if stale is not None:
       recent_equipment.remove(stale);tracks.append(stale);candidates=[stale]
     if not candidates and rows:
      ids={str(r['id']) for r in rows}
      candidates=[q for q in tracks if q['id'] not in used and q.get('status')=='review' and q['qty']==qty and abs(q['y']-y)<=5 and ids.intersection(q.get('candidate_ids',[]))]
     prior=min(candidates,key=lambda q:abs(q['y']-y),default=None)
     if prior:
      prior.update(last=t,y=y);used.add(prior['id']);q=prior
      if q.get('status')!='review' or t-q.get('checked',-100)<.33:continue
      retries+=1
     else:
      next_id+=1;used.add(next_id)
      q=dict(id=next_id,name=name,qty=qty,y=y,last=t,first=t);tracks.append(q)
     q['equipment']=kind=='exact' and equipment_rows(rows)
     q['checked']=t;q['kind']=kind;q['candidate_ids']=[str(r['id']) for r in rows]
     family_key=family_key_for(raw) if kind=='attribute' else None
     sage=kind=='attribute' and bool(rows) and all(family_key_for(r['name'])=='현자의원석' for r in rows)
     if sage:family_key='현자의원석'
     same_price=kind=='attribute' and equal_family(rows)
     best=0.;icon_id='';margin=0.;winner=None
     idx=sorted({i for row in rows for i in lookup.get(norm(row['name']),[])})
     # Exact canonical pickups do not use matching for the amount, only icon ownership.
     # Defer that ownership check; resolve it in original order before any ambiguous pickup.
     safe_exact=kind=='exact' and len(rows)==1 and verb=='획득' and price>0 and norm(raw)==norm(rows[0]['name'])
     defer_exact=safe_exact and not diagnostics
     skip_art=kind=='exact' and len(rows)==1 and '주술비법' in norm(name)
     if idx and not skip_art and not defer_exact:
      settle_deferred(deferred,icons,T,M)
      best,icon_id,margin,winner=match_artwork([(icon,icon['crop']) for icon in icons],T,M,idx)
     verified=best>=.90 and margin>=.06
     if legacy_sage_color and not verified and family_key=='현자의원석' and len(idx)>=2:
      color_candidates=[]
      for icon in icons:
       if icon['claimed']:continue
       key=('sage_color',tuple(idx))
       cache=icon.setdefault('scores',{})
       if key not in cache:cache[key]=sage_color_scores(icon['crop'],T,M,idx)
       colors=cache[key];order=np.argsort(colors)[::-1]
       j=int(order[0]);score=float(colors[j]);gap=score-float(colors[order[1]])
       art=cache.get(tuple(idx))
       if score>=.78 and gap>=.16 and art is not None and float(art[j])>=.78:
        color_candidates.append((score,gap,idx[j],icon['id']))
      color_candidates.sort(reverse=True)
      if color_candidates and (len(color_candidates)==1 or color_candidates[0][0]-color_candidates[1][0]>=.08):
       best,margin,winner,icon_id=color_candidates[0];verified=True
       print('Sage crystal color fallback:',G[winner][0]['name'],round(best,3),round(margin,3),flush=True)
     status='trial_counted' if kind=='exact' and verb=='획득' and price else 'review'
     if kind in ('fuzzy','attribute') and verified and winner is not None:
      group=G[winner]
      # Shared artwork cannot identify a variant; conservative price only.
      if kind=='attribute' and len(group)==1 and str(group[0]['id']) in {str(r['id']) for r in rows}:
       name=group[0]['name'];price=value(group)
       if price:status='trial_counted'
      elif kind=='fuzzy' and any(str(r['id']) in {str(v['id']) for v in rows} for r in group):
       eligible=[r for r in group if str(r['id']) in {str(v['id']) for v in rows}]
       name=eligible[0]['name'];price=value(group)
       qty=pickup_quantity(eligible[:1],qty)
       if price:status='trial_counted'
     if same_price and verb=='획득':
      price=value(rows);status='trial_counted'
      allowed={str(r['id']):r for r in rows}
      confirmed=None
      if verified and winner is not None and len(G[winner])==1:
       confirmed=allowed.get(str(G[winner][0]['id']))
      exact=[r for r in rows if norm(r['name'])==norm(raw)]
      if len(exact)==1 and confirmed is None:confirmed=exact[0]
      if confirmed is None and hanja_name:
       confirmed=next((r for r in rows if r['name']==hanja_name),None)
      if confirmed:
       name=confirmed['name'];kind='attribute_confirmed'
       if not paused:attribute_memory[family_key]=name

      elif len(rows)==1:
       name=rows[0]['name'];kind='attribute_single'
      elif family_key!='고대인장' and family_key in attribute_memory:
       name=attribute_memory[family_key];kind='attribute_inferred';attribute_inferred+=1
      else:
       name=family_key+' (미확정)';kind='attribute_unresolved';attribute_unresolved+=1;status='review';price=0
     if not same_price and verified and status=='trial_counted' and winner is not None and not (kind=='exact' and len(rows)==1 and norm(raw)==norm(rows[0]['name'])):
      price=min(price,value(G[winner]))
      if not price:status='review'
     if kind=='excluded_notice' or (kind=='exact' and rows and not price and all(not r.get('include_profit') for r in rows)):
      status='excluded'
     if kind=='exact' and verb=='획득' and len(rows)==1 and not price and '거래불가' not in norm(name):
      status='unpriced'
     if sage and verb=='획득':
      exact_sage=[r for r in rows if norm(r['name'])==norm(raw)]
      if len(exact_sage)==1:
       candidate=exact_sage[0]['name']
       if q.get('sage_ocr')==candidate:q['sage_hits']=q.get('sage_hits',0)+1
       else:q['sage_ocr']=candidate;q['sage_hits']=1
      else:q['sage_hits']=0
      if status!='trial_counted':
       if len(exact_sage)==1 and q.get('sage_hits',0)>=2 and not verified:
        name=exact_sage[0]['name'];price=value(exact_sage);status='trial_counted' if price else 'unpriced';kind='attribute_confirmed'
       else:
        name='현자의원석 (미확정)';price=0;status='review';kind='attribute_unresolved'
      if kind=='attribute_confirmed' and not paused:attribute_memory[family_key]=name
     if kind in ('attribute','attribute_unresolved') and hanja_name and verb=='획득' and not (verified and winner is not None and len(G[winner])==1):
      restored_rows=[r for r in rows if r['name']==hanja_name]
      if len(restored_rows)==1:
       name=hanja_name;price=value(restored_rows);status='trial_counted' if price else 'unpriced';kind='attribute_confirmed'
       if not paused:attribute_memory[family_key]=name
     now_paused,changed=pause_state()
     if paused or now_paused or (a.bridge and a.live and cap.frame_wall<changed):status='paused'
     if defer_exact and status=='trial_counted' and idx and not skip_art:
      candidates=[(icon,icon['crop']) for icon in icons if not icon['claimed']]
      if candidates:deferred.append((idx,candidates))
     if verified and status=='trial_counted':
      for icon in icons:
       if icon['id']==icon_id:icon['claimed']=True
     subtotal=qty*price if status=='trial_counted' else 0
     old=records.get(q['id'])
     q['status']=status
     if status!='review':q['name']=name
     if old is None:events+=1
     if subtotal:
      total+=subtotal;counts[name]+=qty
      if old is not None:recovered+=1
     if status=='excluded':excluded[name]+=qty
     record=[round(q['first'],2),name,qty,status,subtotal,q['id'],icon_id,round(best,3),round(margin,3),round(t,2),raw,kind]
     if old is None or status!='review' or best>old[7] or (sage and old[1]!='현자의원석 (미확정)'):records[q['id']]=record;records_revision+=1
     if status=='review':snapshot(f'review_{q["id"]}',crop[max(0,y-3):min(crop.shape[0],y+24)])
     print(t,name,status,'ocr_qty='+str(ocr_qty),'qty='+str(qty),flush=True)
    tracks.extend(recent_equipment)
    if diagnostics:
     for icon in icons:
      if icon['claimed']:pending.pop(icon['id'],None);finished.add(icon['id'])
     for iid,(at,art,screen) in list(pending.items()):
      if t-at>=10:
       snapshot(f'unclaimed_{iid}_{at:.2f}_icon',art);snapshot(f'unclaimed_{iid}_{at:.2f}_screen',screen);pending.pop(iid,None);finished.add(iid)
     finished.intersection_update(live_icon_ids)
    before_archive=len(records)
    archive_records(records,{q['id'] for q in tracks},t,archived_sums,archived_quantities,ew)
    if len(records)!=before_archive:e.flush()
    if a.bridge:
     if aggregate_revision!=records_revision:
      sums=archived_sums.copy();quantities=archived_quantities.copy()
      for r in records.values():
       if included_record(r):
        sums[r[1]]+=r[4];quantities[r[1]]+=r[2]
      aggregate_items=[dict(name=k,quantity=v,subtotal=sums[k]) for k,v in quantities.items()]
      aggregate_revision=records_revision
     payload=json.dumps(dict(total=total,visible=sorted(visible),items=aggregate_items),ensure_ascii=False)
     if payload!=last_payload:
      if publish_snapshot(out,payload):last_payload=payload;pending_payload=None
      else:pending_payload=payload
     else:pending_payload=None
    if a.bridge and time.monotonic()-last_heartbeat>=1:(out/"heartbeat.txt").touch();last_heartbeat=time.monotonic()
    if a.live:cap.report(total,events)
    elif n%(step*60)==0:print('Scanning',round(t,1),'rows',row_count,flush=True)
  except KeyboardInterrupt:
   print('Stopping; saving results...',flush=True)
  finally:
   ew.writerows(records.values())
   if pending_payload is not None:
    for _ in range(5):
     if publish_snapshot(out,pending_payload):break
     time.sleep(.05)
    else:print("OCR snapshot still locked at shutdown",flush=True)
   for iid,(at,art,screen) in pending.items():
    snapshot(f'unclaimed_{iid}_{at:.2f}_icon',art);snapshot(f'unclaimed_{iid}_{at:.2f}_screen',screen)
 cap.release()
 summary=dict(video_seconds=t,wall_seconds=time.perf_counter()-started,ocr_calls=reader.calls if reader else 0,cache_hits=(reader.hits+reader.numeric_hits) if reader else 0,numeric_cache_hits=reader.numeric_hits if reader else 0,ocr_seconds=reader.seconds if reader else 0,rows=row_count,events=events,trial_total=total,counts=dict(counts),retry_attempts=retries,recovered=recovered,excluded_counts=dict(excluded),attribute_memory=attribute_memory,attribute_inferred=attribute_inferred,attribute_unresolved=attribute_unresolved,attribute_backfilled=attribute_backfilled)
 if a.live:summary.update(cap.metrics())
 (out/'summary.json').write_text(json.dumps(summary,ensure_ascii=False,indent=2),encoding='utf-8');print(summary)
if __name__=='__main__':
 try:main()
 except Exception:
  traceback.print_exc()
  raise

