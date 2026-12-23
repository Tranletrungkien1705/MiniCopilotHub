import{a as e,n as t,r as n,t as r}from"./index-D2SHUNxl.js";var i=e(n(),1),a=r(),o=`
attribute vec2 a_pos;
varying vec2 v_uv;
void main() {
  v_uv = a_pos * 0.5 + 0.5;
  gl_Position = vec4(a_pos, 0.0, 1.0);
}
`,s=`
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
`,c=`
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
`;function l(e,t,n){let r=e.createShader(t);return r?(e.shaderSource(r,n),e.compileShader(r),e.getShaderParameter(r,e.COMPILE_STATUS)?r:(e.deleteShader(r),null)):null}function u(e,t){let n=l(e,e.VERTEX_SHADER,o),r=l(e,e.FRAGMENT_SHADER,t);if(!n||!r)return null;let i=e.createProgram();return i?(e.attachShader(i,n),e.attachShader(i,r),e.linkProgram(i),e.getProgramParameter(i,e.LINK_STATUS)?i:(e.deleteProgram(i),null)):null}function d({preset:e=`vanta-waves`,contained:n=!1}){let r=(0,i.useRef)(null);return(0,i.useEffect)(()=>{let i=r.current;if(!i)return;let a=0,o=!0,l={x:.5,y:.5,tx:.5,ty:.5},d=performance.now(),f=()=>{let e=i.parentElement,t=Math.max(1,n&&e?e.clientWidth:window.innerWidth),r=Math.max(1,n&&e?e.clientHeight:window.innerHeight),a=Math.min(window.devicePixelRatio||1,1.5);return i.width=Math.floor(t*a),i.height=Math.floor(r*a),{w:t,h:r,dpr:a}},p=e=>{let t=i.getBoundingClientRect();t.width<=0||t.height<=0||(l.tx=Math.max(0,Math.min(1,(e.clientX-t.left)/t.width)),l.ty=Math.max(0,Math.min(1,1-(e.clientY-t.top)/t.height)))};window.addEventListener(`pointermove`,p,{passive:!0}),window.addEventListener(`resize`,f,{passive:!0});let m=e===`vanta-net`?null:i.getContext(`webgl`,{alpha:!0,antialias:!1,powerPreference:`low-power`})||i.getContext(`experimental-webgl`);if(m){let t=u(m,e===`vanta-halo`?c:s);if(t){let e=m.createBuffer();m.bindBuffer(m.ARRAY_BUFFER,e),m.bufferData(m.ARRAY_BUFFER,new Float32Array([-1,-1,1,-1,-1,1,1,1]),m.STATIC_DRAW);let r=m.getAttribLocation(t,`a_pos`);m.enableVertexAttribArray(r),m.vertexAttribPointer(r,2,m.FLOAT,!1,0,0);let s=m.getUniformLocation(t,`u_time`),c=m.getUniformLocation(t,`u_res`),u=m.getUniformLocation(t,`u_mouse`),h=m.getUniformLocation(t,`u_contained`);f();let g=0,_=e=>{o&&(a=window.requestAnimationFrame(_),document.hidden||e-g<33||(g=e,l.x+=(l.tx-l.x)*.08,l.y+=(l.ty-l.y)*.08,m.viewport(0,0,i.width,i.height),m.useProgram(t),m.uniform1f(s,(e-d)*.001),m.uniform2f(c,i.width,i.height),m.uniform2f(u,l.x,l.y),m.uniform1f(h,+!!n),m.drawArrays(m.TRIANGLE_STRIP,0,4)))};return a=window.requestAnimationFrame(_),()=>{o=!1,a&&window.cancelAnimationFrame(a),window.removeEventListener(`pointermove`,p),window.removeEventListener(`resize`,f);try{m.deleteBuffer(e),m.deleteProgram(t)}catch{}}}}let h=i.getContext(`2d`);if(!h)return()=>{o=!1,window.removeEventListener(`pointermove`,p),window.removeEventListener(`resize`,f)};let{w:g}=f(),_=g<=640?28:n?34:46,v=Array.from({length:_},(e,t)=>({x:(Math.sin(t*12.9898)*.5+.5-.5)*2.1,y:(Math.cos(t*78.233)*.5+.5-.5)*1.4,z:(t/_-.5)*1.8,phase:t*.7})),y=0,b=e=>{if(!o||(a=window.requestAnimationFrame(b),document.hidden||e-y<33))return;y=e;let{w:r,h:s,dpr:c}={w:i.width/Math.min(window.devicePixelRatio||1,1.5),h:i.height/Math.min(window.devicePixelRatio||1,1.5),dpr:Math.min(window.devicePixelRatio||1,1.5)};h.setTransform(c,0,0,c,0,0),h.clearRect(0,0,r,s),l.x+=(l.tx-l.x)*.06,l.y+=(l.ty-l.y)*.06;let u=(e-d)*5e-4,f=u+(l.x-.5)*.7,p=(l.y-.5)*.4,m=Math.cos(f),g=Math.sin(f),_=Math.cos(p),x=Math.sin(p),S=[];for(let e of v){let t=e.y+Math.sin(u*2+e.phase)*.08,i=e.x*m-e.z*g,a=e.x*g+e.z*m,o=t*_-a*x,c=t*x+a*_+2.6,l=(n?260:420)/Math.max(.6,c);S.push({sx:r*.5+i*l,sy:s*.5+o*l,z:c})}let C=n?`52, 211, 153`:t(),w=n?115:175;for(let e=0;e<S.length;e++){let t=S[e];for(let r=e+1;r<S.length;r++){let e=S[r],i=t.sx-e.sx,a=t.sy-e.sy,o=Math.hypot(i,a);if(o<w){let r=(1-o/w)*(n?.45:.24);h.strokeStyle=`rgba(${C}, ${r.toFixed(3)})`,h.lineWidth=1,h.beginPath(),h.moveTo(t.sx,t.sy),h.lineTo(e.sx,e.sy),h.stroke()}}}for(let e of S){let t=Math.max(1.4,Math.min(3.5,6/e.z));h.fillStyle=`rgba(${C}, ${n?.72:.36})`,h.beginPath(),h.arc(e.sx,e.sy,t,0,Math.PI*2),h.fill()}};return a=window.requestAnimationFrame(b),()=>{o=!1,a&&window.cancelAnimationFrame(a),window.removeEventListener(`pointermove`,p),window.removeEventListener(`resize`,f)}},[e,n]),(0,a.jsx)(`canvas`,{ref:r,className:`vefx-backdrop-canvas`,"aria-hidden":`true`})}export{d as default};