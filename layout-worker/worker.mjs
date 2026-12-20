const primary = "gemini-helium";
const fallback = "gemini-3.1-flash-lite";
const intersects = (a,b) => a[0]<b[2] && b[0]<a[2] && a[1]<b[3] && b[1]<a[3];
const reply = (status, body = "-") => new Response(body, {status, headers: {"Cache-Control":"no-store"}});
const rect = r => Array.isArray(r) && r.length===4 &&
  r.every(n=>Number.isInteger(n)&&n>=0&&n<=100) && r[0]<r[2] && r[1]<r[3];

export default {
 async fetch(request, env) {
  const url=new URL(request.url);
  if (url.pathname!=="/v1/slot" || url.search) return reply(404);
  if (request.method!=="POST") return reply(405);
  const length=Number(request.headers.get("content-length"));
  if(!length||length>2048||request.headers.get("content-type")!=="application/json")return reply(400);
  const data=await request.json().catch(()=>null);
  if(!Array.isArray(data)||data.length!==2)return reply(400);
  const [slots,avoid]=data;
  if(!Array.isArray(slots)||slots.length!==7||!slots.every(rect)||
     !Array.isArray(avoid)||!avoid.length||avoid.length>32||!avoid.every(rect))return reply(400);
  if(!env.GEMINI_API_KEY)return reply(503);
  if(!(await env.CLIENT.limit({key:request.headers.get("CF-Connecting-IP")||"unknown"})).success ||
     !(await env.TOTAL.limit({key:"layout"})).success)return reply(429);
  // Never forward client headers, arbitrary strings, images or prompt text.
  const ids=slots.map((_,i)=>String(i));
  const clear=ids.filter(i=>!avoid.some(r=>intersects(slots[i],r)));
  // Rounding to a 100x100 grid can close a narrow gap. Only the client
  // can settle those ties using the original pixel coordinates.
  const safe=clear.length?clear:ids;
  const prompt="Position a compact desktop overlay. Answer with one allowed digit. Rectangles are [left,top,right,bottom] on a 100x100 screen. "+
    "Never overlap an obstacle when a free option exists. Prefer top center if clear. A text field near the bottom should not move a clear top overlay. If the top is blocked, prefer an outer edge with more surrounding empty space. Avoid the middle of the document. "+
    "Example: if a large video occupies the right two thirds, prefer a free left corner. If all positions overlap, minimize covered area. "+
    "Allowed IDs and rectangles: "+JSON.stringify(safe.map(i=>[i,slots[i]]))+" Obstacles: "+JSON.stringify(avoid);
  if(!/^[A-Za-z0-9._-]{25,180}$/.test(env.GEMINI_API_KEY.trim()))return reply(503,"config");
  const started=Date.now();
  for(const model of [primary,fallback]){
   const remaining=5350-(Date.now()-started);
   if(remaining<500)break;
   try{
   const res=await fetch("https://generativelanguage.googleapis.com/v1beta/models/"+model+":generateContent",{
    method:"POST",redirect:"manual",signal:AbortSignal.timeout(model===primary?4100:remaining),headers:{"x-goog-api-key":env.GEMINI_API_KEY.trim(),"Content-Type":"application/json"},

    body:JSON.stringify({contents:[{parts:[{text:prompt}]}],generationConfig:{
     maxOutputTokens:512,responseMimeType:"text/x.enum",responseSchema:{type:"STRING",enum:safe},
     thinkingConfig:{thinkingLevel:"minimal"}
    }})
   });
   if(res.status===429)return reply(429);
   if(!res.ok){
    if(res.status>=500||res.status===404)continue;
    return reply(502);
   }
   const json=await res.json();
   const answer=json.candidates?.[0]?.content?.parts?.find(p=>!p.thought&&p.text)?.text?.trim();
   if(safe.includes(answer))return new Response(answer,{headers:{"Cache-Control":"no-store","X-Layout-Model":model}});
   }catch{ /* transient failure: try the backup within the same deadline */ }
  }
  return reply(502);
 }
};
