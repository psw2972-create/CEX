import engine as e
import tkinter as tk
from tkinter import filedialog, messagebox
import threading, pathlib, os, sys, time, hashlib, zipfile, re
import cv2, numpy as np

ROOT=pathlib.Path(os.environ.get("LOCALAPPDATA",str(pathlib.Path.home())))/"CUCKOO-Hanja-Collector"
SAMPLES=ROOT/"samples"
MAX=2000

def collect(stop, status):
 cap=None
 try:
  e.P=pathlib.Path(getattr(sys,"_MEIPASS",str(pathlib.Path(__file__).parent)))
  reader=e.Reader()
  frames=0; rows=0; hits=0
  cap=e.LiveCapture(None)
  cv2.setNumThreads(1)
  SAMPLES.mkdir(parents=True,exist_ok=True)
  seen=set(p.stem for p in SAMPLES.glob("*.png"))
  while not stop.is_set() and len(seen)<MAX:
   cap.grab()
   ok,frame=cap.retrieve()
   if not ok:
    status[0]=f"거상 창 대기 · 캡처 {frames} · OCR {rows} · 획득 {hits}"
    continue
   frames+=1
   crop=frame[66:200,:460]
   for y,im in e.lines(crop):
    if stop.is_set():break
    rows+=1
    text=e.norm(reader.read(im))
    # Require a pickup envelope, including common OCR errors; never save arbitrary chat.
    if not re.search(r"\d{1,4}[개매게]를(?:획득|확득|획특|획독)",text):continue
    # Keep unknown suffixes too; OCR is not a ground-truth label.
    # Save all pickup candidates, including unreadable elemental suffixes.
    # Export only the processed item/message row, not full frames or account metadata.
    # Keep the complete pickup row; user reviews ZIP before sharing.
    hits+=1
    key=hashlib.sha256(im.tobytes()+str(im.shape).encode()).hexdigest()
    if key in seen:continue
    if len(seen)>=MAX:break
    success,buf=cv2.imencode(".png",im)
    if success:
     tmp=SAMPLES/(key+".tmp")
     tmp.write_bytes(buf.tobytes());tmp.replace(SAMPLES/(key+".png"));seen.add(key)
   status[0]=f"캡처 {frames} · OCR {rows} · 획득 {hits}"
  if len(seen)>=MAX:status[0]="수집 한도 도달 · ZIP 내보내기"
 except Exception as exc:
  status[0]="오류: "+str(exc)
 finally:
  if cap:cap.release()

def main():
 root=tk.Tk();root.title("CUCKOO 한자 표본 수집기");root.geometry("520x260")
 SAMPLES.mkdir(parents=True,exist_ok=True)
 status=["대기 중"];stop=threading.Event();worker=[None]
 tk.Label(root,text="CUCKOO 한자 표본 수집기",font=("Malgun Gothic",16,"bold")).pack(pady=12)
 tk.Label(root,text="수집 시작 후 거상 창에서 평소처럼 사냥하세요.\n획득 메시지에 캐릭터명이 포함될 수 있습니다. 자동 전송 없음.").pack()
 label=tk.Label(root,text="");label.pack(pady=12)
 def start():
  if worker[0] and worker[0].is_alive():return
  stop.clear();status[0]="시작 중"
  worker[0]=threading.Thread(target=collect,args=(stop,status),daemon=True);worker[0].start()
 def pause():
  stop.set();status[0]="중지 요청"
 def export():
  if worker[0] and worker[0].is_alive():
   messagebox.showinfo("안내","수집 중지를 누른 뒤 잠시 기다려 주세요.");return
  path=filedialog.asksaveasfilename(defaultextension=".zip",initialfile="CUCKOO_hanja_samples.zip",filetypes=[("ZIP","*.zip")])
  if not path:return
  try:
   with zipfile.ZipFile(path,"w",zipfile.ZIP_DEFLATED) as z:
    for p in sorted(SAMPLES.glob("*.png")):z.write(p,"samples/"+p.name)
   messagebox.showinfo("완료","ZIP 저장 완료. 파일을 제보 담당자에게 전달하세요.")
  except Exception as exc:messagebox.showerror("오류",str(exc))
 buttons=tk.Frame(root);buttons.pack()
 for title,cmd in [("수집 시작",start),("수집 중지",pause),("ZIP 내보내기",export)]:
  tk.Button(buttons,text=title,command=cmd,width=13).pack(side="left",padx=3)
 def tick():
  label.config(text=status[0]+" | 저장 "+str(len(list(SAMPLES.glob("*.png"))))+"장")
  root.after(700,tick)
 def close():
  stop.set()
  if worker[0] and worker[0].is_alive():root.after(200,close)
  else:root.destroy()
 root.protocol("WM_DELETE_WINDOW",close);tick();root.mainloop()
if __name__=="__main__":main()
