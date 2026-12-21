const assert = require('node:assert/strict');
const http = require('node:http');
const { spawn } = require('node:child_process');
const path = require('node:path');
let reply = '{"models":[]}';
let hits = 0;
const server = http.createServer((req,res) => {
  assert.equal(req.method,'GET'); assert.equal(req.url,'/api/tags');
  hits++;
  res.setHeader('Content-Type','application/json');
  res.end(reply);
});
function run(model="qwen2.5:7b") {
  return new Promise((resolve,reject) => {
    const p = spawn('powershell.exe',['-NoLogo','-NoProfile','-ExecutionPolicy','RemoteSigned','-File',path.resolve('installer/Repair-LocalAI.ps1'),'-StatusOnly','-Model',model],{env:{...process.env,HTTP_PROXY:'http://127.0.0.1:1',HTTPS_PROXY:'http://127.0.0.1:1'}});
    p.stdout.resume();p.stderr.resume();
    const timeout=setTimeout(()=>{p.kill();reject(new Error('Local status timeout'));},20000);
    p.on('error',e=>{clearTimeout(timeout);reject(e);});
    p.on('close',code=>{clearTimeout(timeout);resolve(code);});
  });
}
server.on('error',e=>{console.error(e);process.exitCode=1;});
server.listen(11434,'127.0.0.1',async()=>{
  try {
    assert.equal(await run(),1); assert.equal(hits,1);
    reply='{"models":[{"name":"qwen2.5:7b","size":100}]}';
    assert.equal(await run(),0); assert.equal(hits,2);
    reply='{"models":[{"name":"qwen2.5:3b","size":100}]}';
    assert.equal(await run('qwen2.5:3b'),0); assert.equal(hits,3);
    reply='{"unexpected":true}';
    assert.equal(await run(),1); assert.equal(hits,4);
    console.log('PASS Windows local AI status via loopback with proxy configured: empty, installed, malformed');
  }catch(e){console.error(e);process.exitCode=1;}finally{server.close();}
});
