const model = "gemini-3.1-flash-lite";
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
  const prompt="Choose an unobtrusive overlay position. Rectangles are [left,top,right,bottom] on a 100 by 100 screen. Prefer zero overlap with controls, avoid dense regions, then minimize distance from slot 0. Output only one digit, the zero-based slot index. Slots="+JSON.stringify(slots)+" Controls="+JSON.stringify(avoid);
  if(!/^[A-Za-z0-9._-]{25,180}$/.test(env.GEMINI_API_KEY.trim()))return reply(503,"config");
  try{
   const res=await fetch("https://generativelanguage.googleapis.com/v1beta/models/"+model+":generateContent",{
    method:"POST",redirect:"manual",signal:AbortSignal.timeout(5500),headers:{"x-goog-api-key":env.GEMINI_API_KEY.trim(),"Content-Type":"application/json"},

    body:JSON.stringify({contents:[{parts:[{text:prompt}]}],generationConfig:{
     maxOutputTokens:128,responseMimeType:"text/x.enum",responseSchema:{type:"STRING",enum:["0","1","2","3","4","5","6"]},
     thinkingConfig:{thinkingLevel:"minimal"}
    }})
   });
   if(!res.ok)return reply(res.status===429?429:502, "upstream-"+res.status);
   const json=await res.json();
   const answer=json.candidates?.[0]?.content?.parts?.find(p=>!p.thought&&p.text)?.text?.trim();
   return /^[0-6]$/.test(answer)?reply(200,answer):reply(502,"format");
  }catch(e){return reply(502,e.name==="TypeError"?"type":e.name==="SyntaxError"?"shape":"network");}
 }
};
