import collections
import csv
import importlib.util
import io
import pathlib
import sys
import types
import unittest
from unittest.mock import patch
import numpy as np

try:
    import cv2
    HAS_CV2 = True
except ImportError:
    HAS_CV2 = False
    sys.modules['cv2'] = types.ModuleType('cv2')
spec = importlib.util.spec_from_file_location('cuckoo', pathlib.Path(__file__).resolve().parents[1] / 'engine.py')
engine = importlib.util.module_from_spec(spec)
spec.loader.exec_module(engine)

class OptimizationTests(unittest.TestCase):
    def test_capture_package_state(self):
        for code,expected in [(15700,'unpackaged'),(122,'packaged'),(5,'unknown')]:
            self.assertEqual(engine.capture_package_state(lambda size,name:code),expected)

    def test_wgc_border_request_and_recovery(self):
        for failure in ('none','unsupported','denied','timeout','closed','legacy','both'):
            with self.subTest(failure=failure):
                attempts=[]
                class FakeCapture:
                    def __init__(self,cursor_capture,draw_border,window_hwnd):
                        attempts.append((cursor_capture,draw_border,window_hwnd))
                        if failure=='unsupported' and draw_border is False:
                            raise ValueError('unsupported')
                    def event(self,fn):
                        setattr(self,fn.__name__,fn)
                        return fn
                    def start_free_threaded(self):
                        if failure=='both' or (failure=='denied' and len(attempts)==1):
                            raise RuntimeError('denied')
                        return self
                    def stop(self):
                        self.on_closed()
                cap=engine.LiveCapture.__new__(engine.LiveCapture)
                cap.capture_generation=0
                cap.control=cap.target=None
                cap.mode='wgc'
                cap.borderless=failure!='legacy'
                module=types.SimpleNamespace(WindowsCapture=FakeCapture)
                with patch.dict(sys.modules,windows_capture=module), patch('builtins.print'):
                    if failure=='both':
                        with self.assertRaises(RuntimeError):
                            cap.start_window(123)
                        self.assertEqual(len(attempts),2)
                        continue
                    cap.start_window(123)
                    if failure in ('timeout','closed'):
                        old=cap.capture
                        cap.retry_default_border(123,failure)
                        old.on_closed()
                        self.assertFalse(cap.closed)
                    expected=[False] if failure=='none' else [None] if failure=='legacy' else [False,None]
                    self.assertEqual(attempts,[(False,x,123) for x in expected])
                    self.assertEqual(cap.mode,'wgc')
                    self.assertEqual(cap.capture_hwnd,123)
                    cap.start_window(456)
                    self.assertEqual(attempts[-1],(False,expected[-1],456))

    def test_locked_snapshot_retry(self):
        import tempfile
        with tempfile.TemporaryDirectory() as path:
            root=pathlib.Path(path)
            live=root/'live.json'
            live.write_text('old')
            with patch.object(engine.os,'replace',side_effect=PermissionError):
                self.assertFalse(engine.publish_snapshot(root,'new'))
                self.assertEqual(live.read_text(),'old')
            self.assertTrue(engine.publish_snapshot(root,'new'))
            self.assertEqual(live.read_text(),'new')

    def test_worker_stopped_before_loading_models(self):
        import tempfile
        with tempfile.TemporaryDirectory() as path:
            (pathlib.Path(path)/'stop.txt').write_text('1')
            with patch.object(sys,'argv',['engine.py','--bridge','--live','--output',path]), patch.object(engine,'Reader') as reader:
                engine.main()
                reader.assert_not_called()

    def test_capture_suspended_without_main_or_when_minimized(self):
        import tempfile
        with tempfile.TemporaryDirectory() as path:
            obj=engine.LiveCapture.__new__(engine.LiveCapture)
            obj.target=pathlib.Path(path)/'target.txt'
            obj.u=types.SimpleNamespace(IsWindow=lambda h:True,IsIconic=lambda h:True)
            obj.ct=obj.wt=None
            obj.skipped=0
            obj.capture_generation=1
            stopped=[]
            for h in ('0','77'):
                obj.target.write_text(h)
                obj.control=types.SimpleNamespace(stop=lambda:stopped.append(True))
                obj.latest=object()
                self.assertEqual(obj.retrieve(),(False,None))
                self.assertIsNone(obj.latest)
                self.assertIsNone(obj.capture_hwnd)
                self.assertIsNone(obj.control)
                self.assertEqual(obj.retrieve(),(False,None))
            self.assertEqual(len(stopped),2)
            self.assertEqual(obj.capture_generation,3)

    def test_equipment_quantity(self):
        for category in ('무기','방어구','장신구'):
            self.assertEqual(engine.pickup_quantity([dict(category=category)],41),1)
        for rows in ([],[{}],[dict(category='재료')],[dict(category='무기'),dict(category='재료')]):
            self.assertEqual(engine.pickup_quantity(rows,41),41)
        names=engine.NameIndex()
        names['비영신검'].append(dict(name='비영신검',category='무기',id='1455'))
        reader=types.SimpleNamespace(read=lambda im:'[비영신검]41개를 획득')
        self.assertEqual(engine.retry_pickup(reader,np.zeros((16,128),np.uint8),names,{}),{('비영신검',1)})

    def test_equipment_replay(self):
        import contextlib,json,tempfile
        names=engine.NameIndex()
        names.db_rows=[]
        for i,(name,category) in enumerate([('비영신검','무기'),('화살촉','재료')]):
            row=dict(name=name,id=str(i),category=category,profit_price=100,include_profit=True)
            names.db_rows.append(row)
            names[name].append(row)
        frame=np.zeros((768,1024,3),np.uint8)
        # 3.2 s later: bad OCR on same row, then a second visible pickup.
        schedule={2:[(12,'비영신검',1)],50:[(12,'비영신검',41)],51:[(12,'비영신검',1),(32,'비영신검',1)],52:[(12,'화살촉',41)],100:[(12,'비영신검',1)]}
        class Capture:
            n=0
            def get(self,k):return 15
            def grab(self):self.n+=1;return self.n<=101
            def retrieve(self):return True,frame
            def release(self):pass
        cap=Capture()
        def lines(*args,**kwargs):
            for y,name,q in schedule.get(cap.n,[]):
                yield y,np.zeros((16,128),np.uint8),None
        def recognize(*args,**kwargs):
            y,name,q=next(current[0])
            return '[%s]%d개를 획득'%(name,q),None
        current=[None]
        def observed(*args,**kwargs):
            current[0]=iter(schedule.get(cap.n,[]))
            return lines()
        with tempfile.TemporaryDirectory() as path,contextlib.ExitStack() as stack:
            stack.enter_context(patch.object(sys,'argv',['engine.py','test','--output',path]))
            stack.enter_context(patch.object(engine.cv2,'VideoCapture',return_value=cap))
            stack.enter_context(patch.multiple(engine,database=lambda:names,load=lambda rows:([],[],[]),
                Reader=lambda:types.SimpleNamespace(calls=0,hits=0,numeric_hits=0,seconds=0),
                HanjaV3=lambda:types.SimpleNamespace(recover=lambda *a:{}),
                IconTracker=lambda:types.SimpleNamespace(observe=lambda *a:[]),
                lines=observed,recognize_row=recognize))
            with contextlib.redirect_stdout(io.StringIO()):engine.main()
            result=json.loads((pathlib.Path(path)/'summary.json').read_text(encoding='utf-8'))
            self.assertEqual(result['counts'],{'비영신검':3,'화살촉':41})
            self.assertEqual(result['trial_total'],4400)

    def test_capture_cropped_pixels(self):
        rng=np.random.default_rng(39)
        for w,h in [(1024,768),(1280,960),(1440,1080),(1536,1152),(1920,1080),(1920,1440),(800,600)]:
            for profile in ['scaled','native']:
                if profile=='native' and w<1024: continue
                ch=min(h,max(200 if profile=='native' else 0,(h*200+767)//768+2))
                for x,y,r,b in [(0,0,0,0),(8,31,8,8),(2,43,2,1)]:
                    raw=rng.integers(0,256,(h+y+b,w+x+r,4),dtype=np.uint8)
                    geometry=(w,h,ch,(raw.shape[1],raw.shape[0],x,y))
                    dims,roi,owned=engine.copy_capture(raw,geometry)
                    self.assertEqual(dims,raw.shape[:2])
                    self.assertEqual(roi,(x,y,w,ch))
                    np.testing.assert_array_equal(owned,raw[y:y+ch,x:x+w,:3])
                    self.assertFalse(np.shares_memory(owned,raw))
    def test_capture_unknown_geometry_falls_back(self):
        raw=np.zeros((800,1100,4),np.uint8)
        dims,roi,owned=engine.copy_capture(raw,(1024,768,202,None))
        self.assertIsNone(roi)
        self.assertEqual(owned.shape,raw.shape)
        self.assertFalse(np.shares_memory(owned,raw))
        self.assertIsNone(engine.capture_rect(dims,1024,768,202,(1100,800,0,100)))
    def test_native_reuse_does_not_leave_stale_pixels(self):
        frame=np.full((768,1024,3),255,np.uint8)
        for w in (1024,1280,1536,1920):
            im=np.random.default_rng(w).integers(0,256,(250,w,3),dtype=np.uint8)
            expected=np.zeros_like(frame);expected[:200,:460]=im[:200,:460]
            center=w//2-512
            expected[:105,300:725]=im[:105,center+300:center+725]
            got=engine.normalize_capture(im,w,960,'native',frame)
            self.assertIs(got,frame)
            np.testing.assert_array_equal(got,expected)
            queued=got[:200].copy()
            got.fill(0)
            np.testing.assert_array_equal(queued,expected[:200])
    @unittest.skipUnless(HAS_CV2,'OpenCV required for scaled resize')
    def test_scaled_reuse_matches_original_cv2(self):
        rng=np.random.default_rng(638)
        frame=np.empty((768,1024,3),np.uint8)
        for w,h in [(1024,768),(1280,960),(1536,1152),(800,600),(1920,1080)]:
            im=rng.integers(0,256,((h*200+767)//768+2,w,3),dtype=np.uint8)
            expected=np.zeros_like(frame);rh=min(768,round(im.shape[0]*768/h))
            expected[:rh]=cv2.resize(im,(1024,rh))
            np.testing.assert_array_equal(engine.normalize_capture(im,w,h,'scaled',frame),expected)
    @unittest.skipUnless(HAS_CV2,'OpenCV required for Reader.read')
    def test_reader_tensor_matches_original(self):
        rng=np.random.default_rng(638)
        for fixed in ('dynamic',256):
            r=engine.Reader.__new__(engine.Reader)
            r.h=48;r.input=types.SimpleNamespace(shape=[1,3,48,fixed],name='x')
            r.resize_buffer=r.fixed_buffer=r.input_buffer=r.last_key=None
            r.cache=collections.OrderedDict();r.spans=collections.OrderedDict();r.numeric_cache=collections.OrderedDict()
            r.calls=r.hits=r.numeric_hits=r.seconds=0
            r.labels=['','가','나'];r.labels_space=r.labels+[' ']
            seen=[]
            def run(_,inputs):
                seen.append(inputs['x'].copy())
                return [np.array([[[0,1,0],[1,0,0],[0,0,1]]],np.float32)]
            r.session=types.SimpleNamespace(run=run)
            for w in (72,128,321,512,128):
                im=rng.integers(0,256,(18,w),dtype=np.uint8)
                expected=cv2.resize(im,(max(32,min(1600,round(w*48/18))),48),interpolation=cv2.INTER_CUBIC)
                if isinstance(fixed,int):expected=cv2.resize(expected,(fixed,48))
                expected=np.repeat(expected[None,None,:,:],3,axis=1).astype(np.float32)/127.5-1
                self.assertEqual(r.read(im),'가나')
                np.testing.assert_array_equal(seen[-1],expected)
                self.assertIn(r.last_key,r.spans)
                self.assertEqual(r.read(im),'가나')
    def test_tensor_normalization_numpy_equivalence(self):
        for h in (32,48,64):
            for w in (32,128,321,640,1600):
                im=np.random.default_rng(h+w).integers(0,256,(h,w),dtype=np.uint8)
                old=np.repeat(im[None,None,:,:],3,axis=1).astype(np.float32)/127.5-1
                dst=np.empty_like(old);np.copyto(dst,im[None,None,:,:]);dst/=127.5;dst-=1
                np.testing.assert_array_equal(old,dst)
    def test_resolve_cache_result_matches_uncached(self):
        names=engine.NameIndex()
        for i,name in enumerate(['철질려','현자의원석(火)','현자의원석(水)','검','미확인 유물(고려)(거래불가)']):
            names[engine.norm(name)].append(dict(id=i,name=name,profit_price=100,include_profit=True))
        families=engine.element_families(names)
        for name in ['철질려','혈질려','현자의 원석(火)','현자의원석(나)','검','미확인 유물(고려)(거래불가)','없는품목']:
            self.assertEqual(engine.resolve(name,names,families),engine.resolve_uncached(engine.norm(name),names,families))
            self.assertEqual(engine.resolve(name,names,families),engine.resolve_uncached(engine.norm(name),names,families))
        self.assertEqual(len(names.resolve_cache),7)
    def test_deferred_icon_claim_order_and_expired_candidates(self):
        a={'id':1,'claimed':False,'crop':np.array([1])};b={'id':2,'claimed':False,'crop':np.array([2])}
        def scores(crop,T,M,idx):
            return np.array([.99 if crop[0]==1 else .92])
        deferred=[([1],[(a,a['crop']),(b,b['crop'])]),([1],[(a,a['crop']),(b,b['crop'])])]
        with patch.object(engine,'artwork_scores',scores):
            engine.settle_deferred(deferred,[b],None,None)
        self.assertTrue(a['claimed'])
        self.assertTrue(b['claimed'])
        self.assertEqual(deferred,[])
    def test_pause_baseline_blocks_old_pickups_but_not_new_ones(self):
        old=('old',1);new=('new',2);restart=set()
        self.assertEqual(engine.filter_restart_rows([old],{old},restart,set(),False,True,False,False),[])
        self.assertEqual(engine.filter_restart_rows([old,new],{old,new},restart,{old},True,False,False,True),[new])
        self.assertEqual(engine.filter_restart_rows([],set(),restart,{old,new},False,False,False,False),[])
        self.assertEqual(engine.filter_restart_rows([old],{old},restart,set(),False,False,False,False),[old])
    def test_archiving_keeps_totals_and_recent_review(self):
        def make(rid,name,qty,status,sub,ts,last):
            return [ts,name,qty,status,sub,rid,'',0,0,last,name,'exact']
        records={1:make(1,'gold',2,'trial_counted',200,0,1),2:make(2,'gold',3,'trial_counted',300,2,2),3:make(3,'현자의원석 (미확정)',1,'review',0,3,4),4:make(4,'other',1,'review',0,5,5),5:make(5,'active',1,'trial_counted',50,0,0),6:make(6,'recent',1,'trial_counted',60,18,18)}
        sums=collections.Counter();qty=collections.Counter();stream=io.StringIO()
        engine.archive_records(records,{5},20,sums,qty,csv.writer(stream))
        self.assertEqual(set(records),{5,6})
        self.assertEqual(sums['gold'],500);self.assertEqual(qty['gold'],5)
        self.assertEqual(qty['현자의원석 (미확정)'],1);self.assertEqual(qty['other'],0)
        self.assertEqual(len(stream.getvalue().splitlines()),4)


class AncientSealTests(unittest.TestCase):
    def test_korean_seal_priority(self):
        names=engine.NameIndex()
        for i,(word,suffix) in enumerate(zip(('땅','물','불','바람','뇌'),'土水火風雷')):
            name=f'고대 {word}의 인장({suffix})'
            names[engine.norm(name)].append(dict(id=i,name=name,include_profit=True,profit_price=43332))
        families=engine.element_families(names)
        for row in families['고대인장']:
            base=row['name'].split('(')[0]
            for suffix in ('','(土)','(火)','(水)','(風)','(雷)','(士)','(토)','(±)','()','(土','（火）'):
                raw,qty,verb=engine.messages(f'[테스트]님이 [{base}{suffix}] 2개를 획득하였습니다.')[0]
                rows,kind=engine.resolve(raw,names,families)
                self.assertEqual((rows,kind,engine.value(rows)*qty,verb),([row],'exact',86664,'획득'))
        for text in ('고대인장(士)','고대 얼음의 인장(土)','고대 땅의 인장(거래불가)','고대 땅의 인장 조각'):
            self.assertNotEqual(engine.resolve(text,names,families)[1],'exact')
        self.assertIsNone(engine.korean_seal(engine.norm(row["name"]),[row,row]))
if __name__=='__main__':unittest.main()
