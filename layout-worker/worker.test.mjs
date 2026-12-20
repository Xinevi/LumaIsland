import {test} from "node:test";
import assert from "node:assert/strict";
import worker from "./worker.mjs";

const slots=[[38,3,62,18],[1,1,25,17],[38,1,62,17],[75,1,99,17],[1,82,25,98],[38,82,62,98],[75,82,99,98]];
const allow={limit:async()=>({success:true})};
const env={CLIENT:allow,TOTAL:allow,GEMINI_API_KEY:"x".repeat(32)};
function run(){
 const body=JSON.stringify([slots,[[39,0,64,20],[0,0,22,19],[0,78,66,100]]]);
 return worker.fetch(new Request("https://example.org/v1/slot",{method:"POST",body,
   headers:{"Content-Type":"application/json","Content-Length":String(body.length)}}),env);
}
const answer=text=>Response.json({candidates:[{content:{parts:[{text}]}}]});
for(const mode of ["ok","network","bad slot","503","429"]){
 test(mode,async t=>{
  const models=[];
  let choices;
  t.mock.method(globalThis,"fetch",async (url,opts)=>{
   models.push(url.split("/").pop().split(":")[0]);
   choices=JSON.parse(opts.body).generationConfig.responseSchema.enum;
   if(models.length===1){
    if(mode==="network")throw Error();
    if(mode==="bad slot")return answer("1");
    if(mode==="503"||mode==="429")return new Response(null,{status:Number(mode)});
   }
   return answer("3");
  });
  const r=await run();
  assert.deepEqual(choices,["3","6"]);
  assert.equal(models[0],"gemini-3.1-flash-lite");
  if(mode==="429"){assert.equal(models.length,1);assert.equal(r.status,429);return;}
  if(mode==="ok")assert.equal(models.length,1);
  else assert.equal(models[1],"gemini-helium");
  assert.equal(r.headers.get("X-Layout-Model"),models.at(-1));
  assert.equal(await r.text(),"3");
 });
}
