'use strict';
const fs=require('fs'),path=require('path'),http=require('http'),crypto=require('crypto');
const {spawn}=require('child_process'),{once}=require('events');
const root=path.resolve(__dirname,'..'), fixture=fs.mkdtempSync(path.join(root,'artifacts/upload-test/run-'));
const destination=path.join(fixture,'received'), source=path.join(fixture,'source');
fs.mkdirSync(destination);fs.mkdirSync(source);
let backend,chrome,server,passed=0;
function check(ok,label) { if(!ok)throw Error(label);console.log('PASS '+(++passed)+' '+label); }
async function poll(test, limit=150) { for(let n=0;n<limit;n++){if(await test())return;await new Promise(r=>setTimeout(r,100));}throw Error('fixture wait timeout'); }
async function run() {
  backend=spawn(path.join(root,'artifacts/upload-test/UploadFixture.exe'),[path.join(root,'dist/WorkBridge.exe'),fixture],{windowsHide:true,stdio:['ignore','pipe','pipe']});
  backend.stderr.on('data',data=>process.stderr.write(data));
  const port=Number((await once(backend.stdout,'data'))[0].toString().trim());
  async function call(route,params,method='POST',body) {
    const response=await fetch('http://127.0.0.1:'+port+route+'?'+new URLSearchParams({p:destination,...params}),{method,body,signal:AbortSignal.timeout(10000)});
    return response.json();
  }
  check((await call('/fs/mkdir',{r:'자료/하위/빈폴더'})).folders===1,'actual HTTP creates nested empty folders');
  for(const bad of ['../escape','a/../../escape','/absolute','C:/outside','a\\b','good/../bad','a//b','CON/x','a./b','a /b']) {
    check(!(await call('/fs/mkdir',{r:bad})).ok,'reject unsafe relative folder '+JSON.stringify(bad));
  }
  check(!(await call('/fs/mkdir',{r:'get-mutation'},'GET')).ok,'folder upload endpoint rejects GET');
  const outside=path.join(fixture,'outside');fs.mkdirSync(outside);
  fs.symlinkSync(outside,path.join(destination,'junction'),'junction');
  check(!(await call('/fs/mkdir',{r:'junction/escape'})).ok&&!fs.existsSync(path.join(outside,'escape')),'existing junction cannot escape destination');
  const payload=crypto.randomBytes(1024*1024),form=new FormData();form.append('f',new Blob([payload]),'내용.bin');
  check((await call('/fs/put',{r:'자료/하위',n:'내용.bin'},'POST',form)).ok&&fs.readFileSync(path.join(destination,'자료/하위/내용.bin')).equals(payload),'multipart file preserves all bytes under nested folder');
  const again=new FormData();again.append('f',new Blob(['second']),'내용.bin');await call('/fs/put',{r:'자료/하위',n:'내용.bin'},'POST',again);
  check(fs.readFileSync(path.join(destination,'자료/하위/내용.bin')).equals(payload)&&fs.readFileSync(path.join(destination,'자료/하위/내용 (2).bin'),'utf8')==='second','same-name upload preserves existing file');
  const partial=http.request({host:'127.0.0.1',port,method:'POST',path:'/fs/put?'+new URLSearchParams({p:destination,n:'incomplete.bin'}),headers:{'Content-Length':1000000,'Content-Type':'multipart/form-data; boundary=partial'}});
  partial.on('error',()=>{});partial.write('--partial\r\nContent-Disposition: form-data; name="f"; filename="incomplete.bin"\r\n\r\n'+'.'.repeat(1024));
  await poll(()=>fs.existsSync(path.join(destination,'incomplete.bin.올리는중')));partial.destroy();
  await poll(()=>!fs.existsSync(path.join(destination,'incomplete.bin.올리는중')));
  check(!fs.existsSync(path.join(destination,'incomplete.bin')),'interrupted HTTP upload removes partial file');
  let dropOneChunkAck=false, droppedChunkAck=false;
  server=http.createServer((request,response)=>{
    if(request.url.startsWith('/fs/')) {
      const upstream=http.request({host:'127.0.0.1',port,path:request.url,method:request.method,headers:request.headers},reply=>{
        if(dropOneChunkAck && request.url.startsWith('/fs/upload/chunk?')) {
          dropOneChunkAck=false; droppedChunkAck=true;
          reply.resume();reply.on('end',()=>response.destroy());
          return; // Simulate lost response AFTER server committed the chunk.
        }
        response.writeHead(reply.statusCode,reply.headers);reply.pipe(response);
      });
      upstream.on('error',()=>{response.writeHead(502);response.end();});request.pipe(upstream);return;
    }
    if(request.url==='/peers'){response.setHeader('Content-Type','application/json');response.end('{"peers":[]}');return;}
    if(request.url==='/sha256.mjs'){response.setHeader('Content-Type','text/javascript');response.end(fs.readFileSync(path.join(root,'web-mcp/sha256.mjs')));return;}
    const asset=['/viewer.js','/upload-chunks.js','/media.js','/jpeg-worker.js'].includes(request.url)?request.url.slice(1):'viewer.html';
    response.setHeader('Content-Type',asset.endsWith('.js')?'text/javascript':'text/html');response.end(fs.readFileSync(path.join(root,'web',asset)));
  });
  server.on('upgrade',(_,socket)=>socket.destroy());server.listen(0,'127.0.0.1');await once(server,'listening');
  const {browser}=await import('../web-mcp/test/browser-helper.mjs');
  // A non-localhost hostname is genuinely insecure even when mapped to loopback.
  chrome=await browser(path.join(fixture,'chrome'),{args:['--host-resolver-rules=MAP upload.test 127.0.0.1','--no-proxy-server']});
  const send=chrome.command;
  const evaluate=async expression=>{
    const result=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
    if(result.exceptionDetails)throw Error(JSON.stringify(result.exceptionDetails));
    return result.result?.value;
  };
  await send('Page.navigate',{url:'http://upload.test:'+server.address().port+'/'});
  await poll(()=>evaluate('typeof fsGo === "function"'));
  check(await evaluate('!window.isSecureContext && !window.crypto.subtle'),'HTTP browser context has no Web Crypto SHA-256');
  await evaluate('fsBox.classList.add("on"); hideMsg(); fsGo('+JSON.stringify(destination)+')');
  await poll(()=>evaluate('fsCur === '+JSON.stringify(destination)));
  const pick=async(selector,paths)=>{const dom=await send('DOM.getDocument');const node=await send('DOM.querySelector',{nodeId:dom.root.nodeId,selector});await send('DOM.setFileInputFiles',{nodeId:node.nodeId,files:paths});};
  const first=path.join(source,'하나.txt'),second=path.join(source,'빈파일.txt');fs.writeFileSync(first,'한글 content');fs.writeFileSync(second,'');
  await pick('#fsPick',[first,second]);await poll(()=>evaluate('uploadJob === null'));
  check(fs.readFileSync(path.join(destination,'하나.txt'),'utf8')==='한글 content'&&fs.statSync(path.join(destination,'빈파일.txt')).size===0,'real Chrome multi-file picker uploads text and zero-byte files');
  const folder=path.join(source,'선택폴더');fs.mkdirSync(path.join(folder,'하위'),{recursive:true});fs.writeFileSync(path.join(folder,'하위','중첩.txt'),'nested');
  for(let n=0;n<125;n++)fs.writeFileSync(path.join(folder,n+'.txt'),'file '+n);
  const folderStarted=Date.now();
  await pick('#fsFolderPick',[folder]);
  // 디렉터리 선택은 브라우저가 비동기로 열거한 뒤 change를 발생시킨다.
  await poll(()=>evaluate('document.getElementById("fsFolderPick").files.length === 126'));
  await poll(()=>evaluate('uploadJob === null && document.getElementById("fsUploadStatus").textContent.includes("126/126")'));
  check(fs.readFileSync(path.join(destination,'선택폴더/하위/중첩.txt'),'utf8')==='nested'&&fs.existsSync(path.join(destination,'선택폴더/124.txt')),'real Chrome folder picker preserves more than 100 files and nested paths');
  console.log('MEASURE 126 small files, loopback HTTP: '+(Date.now()-folderStarted)+' ms');
  check((await evaluate('document.getElementById("fsUploadStatus").textContent')).includes('126/126'),'completion summary survives file-list refresh');
  await send('Emulation.setDeviceMetricsOverride',{width:390,height:844,deviceScaleFactor:1,mobile:true});
  check(await evaluate('document.querySelector("#files .card").getBoundingClientRect().right <= innerWidth && document.querySelector("#files .hd").scrollWidth <= document.querySelector("#files .hd").clientWidth'),'upload controls fit a 390px mobile viewport');
  const shot=await send('Page.captureScreenshot',{format:'png'});fs.writeFileSync(path.join(fixture,'upload-mobile.png'),Buffer.from(shot.data,'base64'));
  // 130MiB real Chrome file-picker upload through the proxy and HTTP fixture.
  // Every request must be <=2MiB multipart, not a monolithic >100MB POST.
  const big=path.join(source,'대용량-130MiB.bin'), bigDest=path.join(destination,path.basename(big));
  const piece=crypto.randomBytes(2*1024*1024), expected=crypto.createHash('sha256');
  const fd=fs.openSync(big,'w');
  try { for(let i=0;i<65;i++){fs.writeSync(fd,piece);expected.update(piece);} } finally {fs.closeSync(fd);}
  dropOneChunkAck=true;
  const began=Date.now();
  await pick('#fsPick',[big]);
  await poll(()=>evaluate('uploadJob !== null'),100);
  await poll(()=>evaluate('uploadJob === null'),1800);
  const err=await evaluate('document.getElementById("fsUploadErrorList").textContent');
  check(fs.existsSync(bigDest) && fs.statSync(bigDest).size===130*1024*1024,'Chrome HTTP uploads a 130MiB file through 2MiB requests: '+err);
  const actual=crypto.createHash('sha256');
  await new Promise((resolve,reject)=>{const s=fs.createReadStream(bigDest);s.on('data',part=>actual.update(part));s.on('end',resolve);s.on('error',reject);});
  check(actual.digest('hex')===expected.digest('hex'),'130MiB upload passes end-to-end SHA256 validation');
  check(droppedChunkAck,'Lost chunk acknowledgement exercised automatic server-offset reconciliation');
  check(!(await evaluate('Object.keys(localStorage).some(k=>k.startsWith("rc-chunk-v2:"))')),'Completed large upload clears stored resume ID');
  console.log('MEASURE Chrome HTTP 130MiB loopback upload '+(Date.now()-began)+' ms');
  fs.unlinkSync(big);fs.unlinkSync(bigDest);
  console.log('Upload integration: '+passed+' passed');console.log('Fixture: '+fixture);
}
run().catch(error=>{console.error(error);process.exitCode=1;}).finally(async()=>{if(chrome)await chrome.close();if(backend)backend.kill();if(server){server.closeAllConnections();server.close();}});
