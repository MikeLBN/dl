import ctypes, ctypes.wintypes as w, hashlib, http.server, os, re, shutil, socketserver, statistics, subprocess, sys, tempfile, threading, time
BIG=os.urandom(12*1024*1024); SMALL=os.urandom(200*1024)
class H(http.server.BaseHTTPRequestHandler):
    protocol_version='HTTP/1.1'
    def log_message(self,*a): pass
    def do_HEAD(self): self.go(False)
    def do_GET(self): self.go(True)
    def go(self, body):
        big='big' in self.path; d=BIG if big else SMALL; a,b=0,len(d)-1
        m=re.match(r'bytes=(\d+)-(\d*)', self.headers.get('Range','') or '')
        if m: a=int(m[1]); b=min(int(m[2]) if m[2] else b, b)
        self.send_response(206 if m else 200)
        if m: self.send_header('Content-Range',f'bytes {a}-{b}/{len(d)}')
        self.send_header('Content-Length',str(b-a+1)); self.send_header('Accept-Ranges','bytes'); self.end_headers()
        if not body: return
        try:
            for p in range(a,b+1,16384):
                self.wfile.write(d[p:min(p+16384,b+1)])
                if big: time.sleep(0.05)
        except OSError: pass
class S(socketserver.ThreadingMixIn, http.server.HTTPServer): daemon_threads=True
srv=S(('127.0.0.1',0),H); threading.Thread(target=srv.serve_forever,daemon=True).start()
base='http://127.0.0.1:%d/'%srv.server_port
u=ctypes.windll.user32
CB=ctypes.WINFUNCTYPE(ctypes.c_bool,w.HWND,w.LPARAM)
def titles(pid):
    out=[]
    def f(h,_):
        p=w.DWORD(); u.GetWindowThreadProcessId(h,ctypes.byref(p))
        if p.value==pid and u.IsWindowVisible(h):
            b=ctypes.create_unicode_buffer(300); u.GetWindowTextW(h,b,300)
            if b.value: out.append(b.value)
        return True
    u.EnumWindows(CB(f),0); return out
def until(f,t=30):
    t0=time.perf_counter()
    while time.perf_counter()-t0<t:
        if f(): return
        time.sleep(0.004)
    raise Exception('timeout')
def run(exe, res, v):
    data=tempfile.mkdtemp(); out=tempfile.mkdtemp(); env=dict(os.environ,DL_DATA=data)
    open(data+'\\settings.ini','w').write('OnClose=quit\nIPv6=off\nWidget=0\n')
    go=lambda *a: subprocess.Popen([exe,*a],env=env)
    def t(name,start,cond):
        t0=time.perf_counter(); p=start(); until(cond if name!='window open' else (lambda: titles(p.pid))); res.setdefault((name,v),[]).append((time.perf_counter()-t0)*1000); return p
    full=lambda n,s: (lambda: os.path.exists(out+'\\'+n) and os.path.getsize(out+'\\'+n)==s and not os.path.exists(out+'\\'+n+'.aria2'))
    main=None
    def first():
        nonlocal main; main=go('-dir',out,base+'a.bin'); return main
    t('1 dl closed: file downloaded',first,full('a.bin',len(SMALL)))
    time.sleep(1.13)
    t('2 dl open: file downloaded',lambda:go('-dir',out,base+'b.bin'),full('b.bin',len(SMALL)))
    time.sleep(1.27)
    T=lambda: ' | '.join(titles(main.pid))
    t('3 added: window shows it',lambda:go('-dir',out,base+'big.bin'),lambda:'%' in T())
    time.sleep(1.41)
    t('4 pause: window shows it',lambda:go('-pause-all'),lambda:'Paused' in T())
    time.sleep(1.19)
    t('5 resume: window shows it',lambda:go('-resume-all'),lambda:'%' in T())
    time.sleep(1.5)
    t('6 quit during a download',lambda:go('-quit'),lambda:main.poll() is not None)
    ses=open(data+'\\session.txt').read(); part=os.path.exists(out+'\\big.bin.aria2')
    main=go('-show')
    until(full('big.bin',len(BIG)),60)
    ok=hashlib.md5(open(out+'\\big.bin','rb').read()).digest()==hashlib.md5(BIG).digest()
    print('RESUME',v,'in session',base+'big.bin' in ses,'partial kept',part,'file correct',ok)
    q=go('-quit'); main.wait(20); q.wait(20)
res={}
for i in range(int(sys.argv[1])):
    for v in ('old','new'):
        try: run(os.path.abspath(v)+'\\dl.exe',res,v)
        except Exception as e: print('BENCHFAIL',v,i,repr(e)); subprocess.run('taskkill /f /im dl.exe & taskkill /f /im aria2c.exe',shell=True)
for n in sorted({k[0] for k in res}):
    print('MEDIAN %-34s old %5.0f ms   new %5.0f ms'%(n,*(statistics.median(res.get((n,v),[-1])) for v in ('old','new'))), {v:[round(x) for x in res.get((n,v),[])] for v in ('old','new')})
