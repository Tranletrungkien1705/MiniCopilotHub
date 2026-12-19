import{n as e,r as t,t as n}from"./index-C8CkpaOE.js";var r=t(e(),1),i=n(),a=`
attribute vec2 a_pos;
varying vec2 v_uv;
void main() {
  v_uv = a_pos * 0.5 + 0.5;
  gl_Position = vec4(a_pos, 0.0, 1.0);
}
`,o=`
precision mediump float;
varying vec2 v_uv;
uniform float u_time;
uniform vec2 u_res;
uniform vec2 u_mouse;
uniform float u_contained;

void main() {
  vec2 uv = (gl_FragCoord.xy / max(u_res, vec2(1.0)));
  vec2 p = (uv - 0.5) * vec2(u_res.x / max(u_res.y, 1.0), 1.0);
  vec2 m = (u_mouse - 0.5) * 0.35;
  float t = u_time * 0.42;

  float w1 = sin(p.x * 4.5 + t + m.x * 4.0) * cos(p.y * 3.8 - t * 0.8 + m.y * 3.0);
  float w2 = sin(p.x * 8.0 - t * 1.1 + p.y * 4.0) * 0.5;
  float h = (w1 + w2) * 0.35 + (1.0 - uv.y) * 0.65;

  float ridge = smoothstep(0.45, 0.92, h);
  float spec = pow(max(0.0, 1.0 - abs(sin((p.x + p.y * 0.6) * 6.0 + w1 * 2.2 - t))), 8.0);

  if (u_contained > 0.5) {
    vec3 darkBase = vec3(0.015, 0.24, 0.14);
    vec3 brightEmerald = vec3(0.07, 0.62, 0.42);
    vec3 col = mix(darkBase, brightEmerald, ridge * 0.6 + spec * 0.32);
    gl_FragColor = vec4(col, 0.58);
  } else {
    vec3 bg = vec3(0.953, 0.965, 0.961);
    vec3 waveTint = vec3(0.06, 0.65, 0.45);
    float alpha = clamp(ridge * 0.14 + spec * 0.12, 0.02, 0.22);
    gl_FragColor = vec4(mix(bg, waveTint, 0.72), alpha);
  }
}
`,s=`
precision mediump float;
varying vec2 v_uv;
uniform float u_time;
uniform vec2 u_res;
uniform vec2 u_mouse;
uniform float u_contained;

void main() {
  vec2 uv = gl_FragCoord.xy / max(u_res, vec2(1.0));
  vec2 p = (uv - 0.5) * vec2(u_res.x / max(u_res.y, 1.0), 1.0);
  vec2 center = (u_mouse - 0.5) * 0.35;
  float d = length(p - center);
  float a = atan(p.y - center.y, p.x - center.x);
  float t = u_time * 0.55;

  float ring1 = smoothstep(0.14, 0.0, abs(d - (0.34 + 0.04 * sin(a * 3.0 + t))));
  float ring2 = smoothstep(0.24, 0.0, abs(d - (0.52 + 0.05 * cos(a * 2.0 - t * 0.7))));
  float glow = exp(-d * 3.2) * (0.55 + 0.25 * sin(t + a * 2.0));

  vec3 c1 = vec3(0.0, 0.44, 0.24);
  vec3 c2 = vec3(0.06, 0.72, 0.51);
  vec3 c3 = vec3(0.22, 0.74, 0.97);
  vec3 mixCol = mix(c1, mix(c2, c3, 0.5 + 0.5 * sin(a + t)), clamp(ring2 + glow, 0.0, 1.0));

  if (u_contained > 0.5) {
    gl_FragColor = vec4(mixCol, clamp(ring1 * 0.55 + ring2 * 0.4 + glow * 0.45, 0.1, 0.68));
  } else {
    gl_FragColor = vec4(mixCol, clamp(ring1 * 0.16 + ring2 * 0.13 + glow * 0.12, 0.02, 0.24));
  }
}
`;function c(e,t,n){let r=e.createShader(t);return r?(e.shaderSource(r,n),e.compileShader(r),e.getShaderParameter(r,e.COMPILE_STATUS)?r:(e.deleteShader(r),null)):null}function l(e,t){let n=c(e,e.VERTEX_SHADER,a),r=c(e,e.FRAGMENT_SHADER,t);if(!n||!r)return null;let i=e.createProgram();return i?(e.attachShader(i,n),e.attachShader(i,r),e.linkProgram(i),e.getProgramParameter(i,e.LINK_STATUS)?i:(e.deleteProgram(i),null)):null}function u({preset:e=`vanta-waves`,contained:t=!1}){let n=(0,r.useRef)(null);return(0,r.useEffect)(()=>{let r=n.current;if(!r)return;let i=0,a=!0,c={x:.5,y:.5,tx:.5,ty:.5},u=performance.now(),d=()=>{let e=r.parentElement,n=Math.max(1,t&&e?e.clientWidth:window.innerWidth),i=Math.max(1,t&&e?e.clientHeight:window.innerHeight),a=Math.min(window.devicePixelRatio||1,1.5);return r.width=Math.floor(n*a),r.height=Math.floor(i*a),{w:n,h:i,dpr:a}},f=e=>{let t=r.getBoundingClientRect();t.width<=0||t.height<=0||(c.tx=Math.max(0,Math.min(1,(e.clientX-t.left)/t.width)),c.ty=Math.max(0,Math.min(1,1-(e.clientY-t.top)/t.height)))};window.addEventListener(`pointermove`,f,{passive:!0}),window.addEventListener(`resize`,d,{passive:!0});let p=e===`vanta-net`?null:r.getContext(`webgl`,{alpha:!0,antialias:!1,powerPreference:`low-power`})||r.getContext(`experimental-webgl`);if(p){let n=l(p,e===`vanta-halo`?s:o);if(n){let e=p.createBuffer();p.bindBuffer(p.ARRAY_BUFFER,e),p.bufferData(p.ARRAY_BUFFER,new Float32Array([-1,-1,1,-1,-1,1,1,1]),p.STATIC_DRAW);let o=p.getAttribLocation(n,`a_pos`);p.enableVertexAttribArray(o),p.vertexAttribPointer(o,2,p.FLOAT,!1,0,0);let s=p.getUniformLocation(n,`u_time`),l=p.getUniformLocation(n,`u_res`),m=p.getUniformLocation(n,`u_mouse`),h=p.getUniformLocation(n,`u_contained`);d();let g=0,_=e=>{a&&(i=window.requestAnimationFrame(_),document.hidden||e-g<33||(g=e,c.x+=(c.tx-c.x)*.08,c.y+=(c.ty-c.y)*.08,p.viewport(0,0,r.width,r.height),p.useProgram(n),p.uniform1f(s,(e-u)*.001),p.uniform2f(l,r.width,r.height),p.uniform2f(m,c.x,c.y),p.uniform1f(h,+!!t),p.drawArrays(p.TRIANGLE_STRIP,0,4)))};return i=window.requestAnimationFrame(_),()=>{a=!1,i&&window.cancelAnimationFrame(i),window.removeEventListener(`pointermove`,f),window.removeEventListener(`resize`,d);try{p.deleteBuffer(e),p.deleteProgram(n)}catch{}}}}let m=r.getContext(`2d`);if(!m)return()=>{a=!1,window.removeEventListener(`pointermove`,f),window.removeEventListener(`resize`,d)};let{w:h}=d(),g=h<=640?28:t?34:46,_=Array.from({length:g},(e,t)=>({x:(Math.sin(t*12.9898)*.5+.5-.5)*2.1,y:(Math.cos(t*78.233)*.5+.5-.5)*1.4,z:(t/g-.5)*1.8,phase:t*.7})),v=0,y=e=>{if(!a||(i=window.requestAnimationFrame(y),document.hidden||e-v<33))return;v=e;let{w:n,h:o,dpr:s}={w:r.width/Math.min(window.devicePixelRatio||1,1.5),h:r.height/Math.min(window.devicePixelRatio||1,1.5),dpr:Math.min(window.devicePixelRatio||1,1.5)};m.setTransform(s,0,0,s,0,0),m.clearRect(0,0,n,o),c.x+=(c.tx-c.x)*.06,c.y+=(c.ty-c.y)*.06;let l=(e-u)*5e-4,d=l+(c.x-.5)*.7,f=(c.y-.5)*.4,p=Math.cos(d),h=Math.sin(d),g=Math.cos(f),b=Math.sin(f),x=[];for(let e of _){let r=e.y+Math.sin(l*2+e.phase)*.08,i=e.x*p-e.z*h,a=e.x*h+e.z*p,s=r*g-a*b,c=r*b+a*g+2.6,u=(t?260:420)/Math.max(.6,c);x.push({sx:n*.5+i*u,sy:o*.5+s*u,z:c})}let S=t?`52, 211, 153`:`0, 112, 60`,C=t?115:175;for(let e=0;e<x.length;e++){let n=x[e];for(let r=e+1;r<x.length;r++){let e=x[r],i=n.sx-e.sx,a=n.sy-e.sy,o=Math.hypot(i,a);if(o<C){let r=(1-o/C)*(t?.45:.24);m.strokeStyle=`rgba(${S}, ${r.toFixed(3)})`,m.lineWidth=1,m.beginPath(),m.moveTo(n.sx,n.sy),m.lineTo(e.sx,e.sy),m.stroke()}}}for(let e of x){let n=Math.max(1.4,Math.min(3.5,6/e.z));m.fillStyle=`rgba(${S}, ${t?.72:.36})`,m.beginPath(),m.arc(e.sx,e.sy,n,0,Math.PI*2),m.fill()}};return i=window.requestAnimationFrame(y),()=>{a=!1,i&&window.cancelAnimationFrame(i),window.removeEventListener(`pointermove`,f),window.removeEventListener(`resize`,d)}},[e,t]),(0,i.jsx)(`canvas`,{ref:n,className:`vefx-backdrop-canvas`,"aria-hidden":`true`})}export{u as default};