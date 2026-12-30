namespace Snapback;

/// <summary>Draws one moment of the timeline on the graphics card: crop, framing, effects and transitions. Used live and for rendering.</summary>
public sealed class Comp : IDisposable
{
    const string Common = """
    in vec2 uv; out vec4 o;
    float luma(vec3 c){ return dot(c, vec3(0.2126,0.7152,0.0722)); }
    float hash(vec2 p){ vec3 q=fract(vec3(p.xyx)*0.1031); q+=dot(q,q.yzx+33.33); return fract((q.x+q.y)*q.z); }
    vec3 cat(sampler2D t, vec2 u, vec2 sz){
      vec2 p=u*sz, c=floor(p-0.5)+0.5, f=p-c; vec2 w0=f*(-0.5+f*(1.0-0.5*f)), w1=1.0+f*f*(-2.5+1.5*f), w2=f*(0.5+f*(2.0-1.5*f)), w3=f*f*(-0.5+0.5*f), w12=w1+w2;
      vec2 a=(c-1.0)/sz, b=(c+w2/w12)/sz, d=(c+2.0)/sz; vec3 r=vec3(0);
      r+=texture(t,vec2(a.x,a.y)).rgb*w0.x*w0.y; r+=texture(t,vec2(b.x,a.y)).rgb*w12.x*w0.y; r+=texture(t,vec2(d.x,a.y)).rgb*w3.x*w0.y;
      r+=texture(t,vec2(a.x,b.y)).rgb*w0.x*w12.y; r+=texture(t,vec2(b.x,b.y)).rgb*w12.x*w12.y; r+=texture(t,vec2(d.x,b.y)).rgb*w3.x*w12.y;
      r+=texture(t,vec2(a.x,d.y)).rgb*w0.x*w3.y; r+=texture(t,vec2(b.x,d.y)).rgb*w12.x*w3.y; r+=texture(t,vec2(d.x,d.y)).rgb*w3.x*w3.y; return clamp(r,0.0,1.0); }
    /* r = source pixels per drawn pixel */
    vec3 hq(sampler2D t, vec2 u, vec2 sz, float r){
      if(r<=1.05) return cat(t,u,sz); int n=int(clamp(ceil(r),2.0,6.0)); vec3 s=vec3(0);
      for(int y=0;y<n;y++) for(int x=0;x<n;x++) s+=texture(t,u+((vec2(x,y)+0.5)/float(n)-0.5)*r/sz).rgb; return s/float(n*n); }

    """;
    const string Crop = """
    uniform sampler2D T; uniform vec2 Src, Out; uniform vec4 Box; uniform float Ang;
    void main(){ vec2 reg=Box.zw*Src; float s=min(Out.x/reg.x, Out.y/reg.y); vec2 q=(uv-0.5)*Out/s; vec2 e=(reg*0.5-abs(q))*s+0.5; float a=radians(Ang), c=cos(a), n=sin(a);
      vec2 p=Box.xy*Src+vec2(q.x*c-q.y*n, q.x*n+q.y*c); vec2 g=min(p,Src-p)*s+0.5; float m=clamp(min(min(e.x,e.y),min(g.x,g.y)),0.0,1.0); o=vec4(hq(T,p/Src,Src,1.0/s)*m,1.0); }
    """;
    const string DimS = "uniform sampler2D T; uniform float Show; void main(){ o=vec4(texture(T,uv).rgb*Show,1.0); }";
    const string Scale = "uniform sampler2D T; uniform vec2 Src; uniform float R; void main(){ o=vec4(hq(T,uv,Src,R),1.0); }";
    const string Half = "uniform sampler2D T; uniform vec2 Src; void main(){ vec2 d=0.5/Src; o=vec4((texture(T,uv+d*vec2(-1,-1))+texture(T,uv+d*vec2(1,-1))+texture(T,uv+d*vec2(-1,1))+texture(T,uv+d*vec2(1,1))).rgb*0.25,1.0); }";
    const string Gauss = """
    uniform sampler2D T; uniform vec2 Dir; uniform float Sig, Boxy;
    void main(){ vec3 s=vec3(0); float w=0.0; float R=Boxy>0.5?Sig*1.73:ceil(Sig*3.0); int n=int(ceil(R)); for(int i=-n;i<=n;i++){ float x=float(i), k=Boxy>0.5?clamp(R+0.5-abs(x),0.0,1.0):exp(-x*x/(2.0*Sig*Sig)); s+=texture(T,uv+Dir*x).rgb*k; w+=k; } o=vec4(s/w,1.0); }
    """;
    const string Framing = """
    uniform sampler2D T,G; uniform vec2 Src,Out; uniform float Fill,Pan,VY,Blur;
    void main(){ float fit=min(Out.x/Src.x,Out.y/Src.y), cov=max(Out.x/Src.x,Out.y/Src.y), s=mix(fit,cov,Fill); vec2 vis=min(Src,Out/s), f=vis*s; vec2 at=vec2((Out.x-f.x)*0.5,(Out.y-f.y)*VY); vec2 p=uv*Out-at;
      vec3 b=vec3(0); if(Blur>0.5){ float bs=max(Out.x/Src.x,Out.y/Src.y); vec2 q=((uv-0.5)*Out/bs)/Src+0.5; b=texture(G,q).rgb; float l=luma(b); b=clamp(mix(vec3(l),b,1.1)-0.07,0.0,1.0); }
      vec2 e=min(p,f-p)+0.5; float m=clamp(min(e.x,e.y),0.0,1.0); vec2 org=vec2((Src.x-vis.x)*Pan,(Src.y-vis.y)*0.5); o=vec4(mix(b,hq(T,(org+p/s)/Src,Src,1.0/s),m),1.0); }
    """;
    const string FxS = """
    uniform sampler2D T,G; uniform vec2 Sz; uniform int K; uniform float A,B,Time,U;
    float ns(float x,float s){ float i=floor(x),f=fract(x); f=f*f*(3.0-2.0*f); return mix(hash(vec2(i,s)),hash(vec2(i+1.0,s)),f)*2.0-1.0; }
    void main(){ vec2 px=1.0/Sz; vec3 c=texture(T,uv).rgb; float asp=Sz.x/Sz.y;
      if(K==1) c*=pow(2.0,A/2.2);
      else if(K==2) c=(c-0.5)*(A>0.0?1.0+A*1.5:1.0+A)+0.5;
      else if(K==3) c=mix(vec3(luma(c)),c,A);
      else if(K==4){ float l=luma(c); c*=vec3(1.0+0.24*A,1.0+0.02*A,1.0-0.28*A); c*=clamp(l/max(luma(c),1e-4),0.0,2.0); }
      else if(K==5) c=mix(c,vec3(luma(c)),A);
      else if(K==6){ float a=radians(B); vec2 d=vec2(cos(a),-sin(a))*A*0.16*Sz.y*px; vec3 s=vec3(0); float j=hash(gl_FragCoord.xy)-0.5; for(int i=0;i<32;i++) s+=texture(T,uv+d*((float(i)+0.5+j)/32.0-0.5)).rgb; c=s/32.0; }
      else if(K==7){ vec3 s=vec3(0); float j=hash(gl_FragCoord.xy); for(int i=0;i<32;i++) s+=texture(T,0.5+(uv-0.5)*(1.0-A*0.45*(float(i)+j)/32.0)).rgb; c=s/32.0; }
      else if(K==8){ vec2 d=px*max(U,0.7); vec3 n=(texture(T,uv+vec2(d.x,0)).rgb+texture(T,uv-vec2(d.x,0)).rgb+texture(T,uv+vec2(0,d.y)).rgb+texture(T,uv-vec2(0,d.y)).rgb)*0.25; c+=(c-n)*A*1.6; }
      else if(K==9){ vec2 q=(uv-0.5)*2.0; float r=length(q)*0.7071, i=mix(0.15,0.85,B); c*=1.0-A*smoothstep(i*0.6,i*0.6+0.55,r); }
      else if(K==10){ float a=radians(B); vec2 d=vec2(cos(a),-sin(a))*A*U*px; c=vec3(texture(T,uv+d).r,c.g,texture(T,uv-d).b); }
      else if(K==11){ vec2 b=vec2(A*U)*px, q=(floor((uv-0.5)/b)+0.5)*b+0.5; vec3 s=vec3(0); for(int y=0;y<4;y++) for(int x=0;x<4;x++) s+=texture(T,q+((vec2(x,y)+0.5)/4.0-0.5)*b).rgb; c=s/16.0; }
      else if(K==12){ vec2 g=floor(uv*Sz/max(U*1.4,1.0)); float n=hash(g+fract(floor(Time*24.0)*0.7213)*vec2(917.0,613.0))-0.5; c+=n*A*0.38*(1.0-0.55*luma(c)); }
      else if(K==13){ float t=Time*B; vec2 d=vec2(ns(t,1.0),ns(t,2.0))*A*0.045; float a=ns(t*0.8,3.0)*A*0.035, z=1.0-A*0.13; vec2 q=(uv-0.5)*vec2(asp,1.0); q=vec2(q.x*cos(a)-q.y*sin(a),q.x*sin(a)+q.y*cos(a))/vec2(asp,1.0); c=texture(T,0.5+q*z+d*vec2(1.0/asp,1.0)).rgb; }
      else if(K==14) c=mix(c,1.0-c,A);
      else if(K==30){ float l=max(c.r,max(c.g,c.b)); c*=smoothstep(0.45,0.95,l); }
      else if(K==31){ vec3 g=texture(G,uv).rgb*A; c=1.0-(1.0-clamp(c,0.0,1.0))*(1.0-clamp(g,0.0,1.0)); }
      o=vec4(clamp(c,0.0,1.0),1.0); }
    """;
    const string TransS = """
    uniform sampler2D A,B; uniform vec2 Sz,D; uniform int K; uniform float P;
    float ez(float x){ return x*x*x*(x*(x*6.0-15.0)+10.0); }
    vec3 ta(vec2 u){ return texture(A,u).rgb; } vec3 tb(vec2 u){ return texture(B,u).rgb; }
    vec3 roll(vec2 u,float f){ vec2 q=u+D*f; float k=floor(dot(D,D)>0.0?dot(q,abs(D))*sign(D.x+D.y):0.0); if(D.x+D.y<0.0) k=-floor(dot(q,abs(D))); return abs(k)<0.5?ta(q):tb(q-D*k); }
    vec2 rot(vec2 u,float a,float z){ float s=Sz.x/Sz.y; vec2 q=(u-0.5)*vec2(s,1.0); q=vec2(q.x*cos(a)-q.y*sin(a),q.x*sin(a)+q.y*cos(a))*z; return q/vec2(s,1.0)+0.5; }
    vec2 mir(vec2 u){ return 1.0-abs(1.0-mod(u,2.0)); }
    vec4 card(vec2 u,float a,bool b){ float s=Sz.x/Sz.y; vec2 q=(u-0.5)*vec2(s,1.0); float c=cos(a),n=sin(a),d=2.2; /* ray against a plane turned about its upright axis */ float den=d*c-q.x*n; if(abs(den)<1e-4) return vec4(0); float x=q.x*d/den; float z=x*n; float y=q.y*(d+z)/d; vec2 t=vec2(x/s,y)+0.5; if(t.x<0.0||t.x>1.0||t.y<0.0||t.y>1.0) return vec4(0); if(b) t.x=1.0-t.x; return vec4((b?tb(t):ta(t))*(0.35+0.65*abs(c)),1.0); }
    void main(){ float s=Sz.x/Sz.y, j=hash(gl_FragCoord.xy), e=ez(P); vec3 c;
      if(K==0) c=mix(ta(uv),tb(uv),P);
      else if(K==1) c=P<0.5?ta(uv)*(1.0-2.0*P):tb(uv)*(2.0*P-1.0);
      else if(K==2){ float w=1.0-abs(2.0*P-1.0); c=mix(P<0.5?ta(uv):tb(uv),vec3(1.0),w*w*(3.0-2.0*w)); }
      else if(K==3){ float v=30.0*P*P*(1.0-P)*(1.0-P); c=vec3(0); for(int i=0;i<40;i++) c+=roll(uv,clamp(e+v*0.16*((float(i)+j)/40.0-0.5),0.0,1.0)); c/=40.0; }
      else if(K==4) c=roll(uv,e);
      else if(K==5){ vec2 q=uv-D*(1.0-e); bool h=q.x>=0.0&&q.x<=1.0&&q.y>=0.0&&q.y<=1.0; vec2 g=max(-q,q-1.0)*vec2(s,1.0); float sh=h?0.0:exp(-max(max(g.x,g.y),0.0)*22.0)*0.6*step(0.001,1.0-e); c=h?tb(q):ta(uv+D*e*0.18)*(1.0-sh); }
      else if(K==6){ float x=D.x>0.0?1.0-uv.x:D.x<0.0?uv.x:D.y>0.0?1.0-uv.y:uv.y; c=mix(ta(uv),tb(uv),smoothstep(0.0,0.04,P*1.04-x)); }
      else if(K==7) c=mix(ta(uv),tb(uv),smoothstep(0.0,0.02,e*0.52-abs(uv.x-0.5)));
      else if(K==8){ vec2 q=(uv-0.5)*vec2(s,1.0); float a=fract(atan(q.x,-q.y)/6.2831853); c=mix(ta(uv),tb(uv),smoothstep(0.0,0.008,P*1.008-a)); }
      else if(K==9){ float r=length((uv-0.5)*vec2(s,1.0)), m=length(vec2(s,1.0))*0.5; c=mix(ta(uv),tb(uv),smoothstep(0.0,0.02,e*(m+0.02)-r)); }
      else if(K==10){ float r=0.07, k=mix(1.0+r,-r-0.02,e), x=uv.x-k; if(x>r){ c=tb(uv)*(1.0-0.45*exp(-(x-r)*14.0)); } else if(x>-r){ float t=asin(clamp(x/r,-1.0,1.0)), up=k+r*(3.14159265-t), dn=k+r*t; if(up<=1.0){ float l=0.55+0.45*cos(t+0.5); c=mix(ta(vec2(up,uv.y)),vec3(0.92),0.55)*l; } else if(x<0.0) c=ta(uv); else c=dn<=1.0?ta(vec2(dn,uv.y)):tb(uv); } else c=ta(uv); }
      else if(K==11){ vec4 t=vec4(0); for(int i=0;i<16;i++){ float q=clamp(P+0.045*((float(i)+j)/16.0-0.5),0.0,1.0), a=ez(q)*3.14159265; t+=card(uv,a,a>1.5707963); } c=t.rgb/16.0; }
      else if(K==12){ c=vec3(0); float sp=2.0*min(P,1.0-P); for(int i=0;i<28;i++){ float f=(float(i)+j)/28.0-0.5; if(P<0.5){ float q=4.0*P*P*P, a=q*6.2831853*0.5+f*sp*sp*0.9; c+=ta(mir(rot(uv,-a,1.0-0.35*sp))); } else { float w=1.0-P, q=4.0*w*w*w, a=-q*6.2831853*0.5+f*sp*sp*0.9; c+=tb(mir(rot(uv,-a,1.0-0.35*sp))); } } c/=28.0; }
      else if(K==13){ vec3 a=vec3(0),b=vec3(0); float q=P*P, w=1.0-P, v=w*w; for(int i=0;i<28;i++){ float f=(float(i)+j)/28.0; a+=ta(0.5+(uv-0.5)*(1.0-0.72*q)*(1.0-0.35*q*f*2.0)); b+=tb(mir(0.5+(uv-0.5)*(1.0+1.1*v)*(1.0-0.5*v*f))); } c=mix(a,b,smoothstep(0.38,0.62,P))/28.0; }
      else if(K==14) c=mix(ta(uv),tb(uv),smoothstep(0.0,0.05,P*1.05-fract(uv.y*9.0)));
      else if(K==15){ float w=1.0-abs(2.0*P-1.0), t=floor(P*14.0); float r=hash(vec2(floor(uv.y*11.0),t)), r2=hash(vec2(floor(uv.y*47.0),t+9.0)); float dx=(r>0.55?(r-0.77)*0.55:0.0)*w+(r2>0.85?(r2-0.92)*0.5:0.0)*w; float sp=0.022*w; bool b=hash(vec2(floor(uv.y*7.0)+31.0,t))<smoothstep(0.25,0.75,P); vec2 q=mir(uv+vec2(dx,0)); vec2 x=vec2(sp,0); c=b?vec3(tb(q+x).r,tb(q).g,tb(q-x).b):vec3(ta(q+x).r,ta(q).g,ta(q-x).b); c*=1.0-0.25*w*step(0.5,fract(uv.y*Sz.y/4.0)); if(hash(vec2(floor(uv.y*23.0),floor(uv.x*9.0)+t*3.0))>1.0-0.07*w) c=1.0-c; }
      else if(K==16){ float w=1.0-abs(2.0*P-1.0), R=w*w*0.075; vec3 a=vec3(0),b=vec3(0); for(int i=0;i<48;i++){ float f=(float(i)+j)/48.0, g=float(i)*2.39996+j*6.28; vec2 q=vec2(cos(g)/s,sin(g))*sqrt(f)*R; a+=ta(mir(uv+q)); b+=tb(mir(uv+q)); } c=mix(a,b,smoothstep(0.2,0.8,P))/48.0; }
      else if(K==17){ float v=30.0*P*P*(1.0-P)*(1.0-P); c=vec3(0); for(int i=0;i<40;i++){ float f=clamp(e+v*0.05*((float(i)+j)/40.0-0.5),0.0,1.0)*3.0, y=uv.y+f, k=floor(y), z=y-k; vec3 q=(k<0.5||(k>1.5&&k<2.5))?ta(vec2(uv.x,z)):tb(vec2(uv.x,z)); float bar=min(z,1.0-z); c+=q*mix(1.0,smoothstep(0.0,0.02,bar),step(0.0005,v)); } c/=40.0; }
      else c=tb(uv);
      o=vec4(c,1.0); }
    """;
    const string FromNv = "uniform sampler2D Y,C; void main(){ float y=(texture(Y,uv).r*255.0-16.0)/219.0; vec2 c=(texture(C,uv+vec2(0.25/float(textureSize(C,0).x),0.0)).rg*255.0-128.0)/224.0; o=vec4(clamp(vec3(y+1.5748*c.y,y-0.187324*c.x-0.468124*c.y,y+1.8556*c.x),0.0,1.0),1.0); }";
    const string ToY = "uniform sampler2D T; void main(){ o=vec4((16.0+219.0*luma(texture(T,uv).rgb))/255.0,0,0,1); }";
    const string ToC = "uniform sampler2D T; uniform vec2 Src; void main(){ vec2 d=vec2(0.5)/Src; vec3 c=vec3(0); for(int y=-1;y<=1;y+=2) for(int x=-1;x<=1;x++) c+=texture(T,uv+vec2(float(x)-0.5,float(y)*0.5)/Src).rgb*(x==0?2.0:1.0); c/=8.0; float l=luma(c); o=vec4((128.0+224.0*(c.b-l)/1.8556)/255.0,(128.0+224.0*(c.r-l)/1.5748)/255.0,0,1); }";
    const string PresentS = """
    uniform sampler2D E,R; uniform vec2 Win; uniform vec4 Er,Rr,Box; uniform float Ang,HasE,Guide; uniform vec2 Es,Rs;
    float bx(vec2 p,vec4 r){ vec2 q=max(r.xy-p,p-r.zw); return max(q.x,q.y); }
    vec3 guide(vec3 c,vec2 p,float k){ float safe=bx(p,vec4(60,130,940,1520)); if(safe>0.0) c*=0.5; c=mix(c,vec3(0.44,0.83,0.95),clamp(3.0-abs(safe)*k,0.0,1.0)*0.85);
      float a=0.0; float y[5]=float[5](850.0,1010.0,1160.0,1310.0,1450.0); for(int i=0;i<5;i++) a=max(a,clamp((44.0-length(p-vec2(1008.0,y[i])))*k+0.5,0.0,1.0)*0.7); a=max(a,clamp(0.5-bx(p,vec4(60,1580,420,1612))*k,0.0,1.0)*0.7); a=max(a,clamp(0.5-bx(p,vec4(60,1640,800,1666))*k,0.0,1.0)*0.55); a=max(a,clamp(0.5-bx(p,vec4(60,1690,660,1716))*k,0.0,1.0)*0.55); return mix(c,vec3(1),a); }
    void main(){ vec2 p=uv*Win; vec3 c=HasE>0.5?vec3(0.022,0.027,0.038):vec3(0); vec2 r=(p-Rr.xy)/Rr.zw; if(r.x>=0.0&&r.x<=1.0&&r.y>=0.0&&r.y<=1.0){ c=hq(R,r,Rs,Rs.x/Rr.z); if(Guide>0.5) c=guide(c,r*vec2(1080,1920),Rr.z/1080.0); }
      else if(HasE>0.5&&bx(p,vec4(Rr.xy,Rr.xy+Rr.zw))<1.5) c=vec3(0.25,0.35,0.6);
      if(HasE>0.5){ vec2 e=(p-Er.xy)/Er.zw; bool in_=e.x>=0.0&&e.x<=1.0&&e.y>=0.0&&e.y<=1.0; if(in_) c=hq(E,e,Es,Es.x/Er.z); vec2 q=p-(Er.xy+Box.xy*Er.zw); float a=radians(-Ang); q=vec2(q.x*cos(a)-q.y*sin(a),q.x*sin(a)+q.y*cos(a)); vec2 h=Box.zw*Er.zw*0.5; vec2 d=abs(q)-h; float D=max(d.x,d.y);
        if(in_&&D>0.0) c=mix(c,vec3(0.02,0.04,0.1),0.62); if(D<0.0&&in_){ vec2 t=abs(abs(q)-h/3.0); if(min(t.x,t.y)<0.6) c=mix(c,vec3(1),0.28); vec2 m=abs(q); if((m.x<1.0&&m.y<9.0)||(m.y<1.0&&m.x<9.0)) c=vec3(1.0,0.82,0.48); }
        if(abs(D)<1.6) c=vec3(1.0,0.82,0.48); vec2 k=abs(abs(q)-h); float H=max(k.x,k.y); vec2 mx=vec2(abs(q.x),k.y), my=vec2(k.x,abs(q.y)); if(H<7.0) c=H<5.2?vec3(1):vec3(0.1,0.15,0.3); else if((mx.x<13.0&&mx.y<4.5)||(my.x<4.5&&my.y<13.0)) c=vec3(1); }
      o=vec4(c,1.0); }
    """;

    readonly Dictionary<string, Gl.Prog> _p = new(); readonly List<Gl.Tex> _free = [], _all = [];
    Gl.Prog P(string name, string src) { if (_p.TryGetValue(name, out var p)) return p.Use(); return (_p[name] = new Gl.Prog(Common + src)).Use(); }
    /// <summary>Build the drawing programs up front so nothing hitches the first time it is used.</summary>
    public void Warm() { P("crop", Crop); P("dim", DimS); P("scale", Scale); P("half", Half); P("gauss", Gauss); P("frame", Framing); P("fx", FxS); P("trans", TransS); P("present", PresentS); P("nv", FromNv); P("y", ToY); P("c", ToC); }
    public Gl.Tex Rent(int w, int h) { w = Math.Max(1, w); h = Math.Max(1, h); int i = _free.FindIndex(t => t.W == w && t.H == h); if (i >= 0) { var t = _free[i]; _free.RemoveAt(i); return t; } var n = new Gl.Tex(w, h); _all.Add(n); return n; }
    public void Give(Gl.Tex t) => _free.Add(t);
    void Trim() { if (_all.Count < 40) return; foreach (var t in _free) { _all.Remove(t); t.Dispose(); } _free.Clear(); }

    Gl.Tex Scaled(Gl.Tex s, int w, int h) { var t = Rent(w, h); P("scale", Scale).Tex("T", s).Set("Src", s.W, s.H).Set("R", (double)s.W / w).Draw(t); return t; }
    Gl.Tex Boxed(Gl.Tex s, CropBox b, int w, int h) { var t = Rent(w, h); P("crop", Crop).Tex("T", s).Set("Src", s.W, s.H).Set("Out", w, h).Set("Box", b.X, b.Y, b.W, b.H).Set("Ang", b.Angle).Draw(t); return t; }
    /// <summary>A blurred copy, possibly smaller than the original. sigma is in the source's pixels.</summary>
    Gl.Tex Blurred(Gl.Tex s, double sigma, bool boxy)
    {
        var t = s; double limit = boxy ? 3 : 5; while (sigma > limit && t.W > 16 && t.H > 16) { var n = Rent((t.W + 1) / 2, (t.H + 1) / 2); P("half", Half).Tex("T", t).Set("Src", t.W, t.H).Draw(n); if (t != s) Give(t); t = n; sigma /= 2; }
        sigma = Math.Max(0.05, sigma); for (int k = 0; k < 2; k++) { var n = Rent(t.W, t.H); P("gauss", Gauss).Tex("T", t).Set("Dir", k == 0 ? 1.0 / t.W : 0, k == 1 ? 1.0 / t.H : 0).Set("Sig", sigma).Set("Boxy", boxy ? 1 : 0).Draw(n); if (t != s) Give(t); t = n; }
        return t;
    }
    Gl.Tex Effects(Gl.Tex t, FxV[] fx, double time)
    {
        double u = Math.Min(t.W, t.H) / 1080.0;
        foreach (var f in fx)
        {
            Gl.Tex n;
            if (f.Code is 20 or 21) { if (f.A < 0.05) continue; var b = Blurred(t, f.A * 0.62 * u, f.Code == 21); if (b.W == t.W) n = b; else { n = Scaled(b, t.W, t.H); Give(b); } }
            else if (f.Code == 22) { var br = Rent(t.W, t.H); One(t, br, 30, 0, 0, null); var b = Blurred(br, Math.Max(1, f.B * u), false); Give(br); n = Rent(t.W, t.H); One(t, n, 31, f.A, 0, b); Give(b); }
            else { n = Rent(t.W, t.H); One(t, n, f.Code, f.A, f.B, null); }
            Give(t); t = n;
        }
        return t;
        void One(Gl.Tex a, Gl.Tex b, int k, double x, double y, Gl.Tex? g) { var p = P("fx", FxS).Tex("T", a).Set("Sz", a.W, a.H).Int("K", k).Set("A", x).Set("B", y).Set("U", u).Set("Time", time % 997); if (g is not null) p.Tex("G", g); p.Draw(b); }
    }

    /// <summary>One clip, cropped and framed to the output shape, with its own effects.</summary>
    Gl.Tex Lay(Scene s, Layer l, Gl.Tex src, int w, int h, bool keepPre, ref Gl.Tex? pre)
    {
        Gl.Tex c; int cw = w, ch = h; if (s.Vertical) { double m = Math.Max(l.Box.W, l.Box.H); cw = Math.Max(2, (int)Math.Round(src.W * l.Box.W / m)); ch = Math.Max(2, (int)Math.Round(src.H * l.Box.H / m)); }
        c = Boxed(src, l.Box, cw, ch); if (keepPre) { pre = Rent(cw, ch); P("scale", Scale).Tex("T", c).Set("Src", cw, ch).Set("R", 1).Draw(pre); }
        if (!s.Over.IsFull) { var n = Boxed(c, s.Over, cw, ch); Give(c); c = n; }
        if (s.Vertical)
        {
            bool blur = s.Blur && s.Fill < 0.995; Gl.Tex? g = blur ? Blurred(c, w / 22.0 * (0.3 + 1.4 * Math.Clamp(s.BlurAmount, 0, 1)) / Math.Max((double)w / cw, (double)h / ch), false) : null; var n = Rent(w, h);
            var p = P("frame", Framing).Tex("T", c).Set("Src", cw, ch).Set("Out", w, h).Set("Fill", Math.Clamp(s.Fill, 0, 1)).Set("Pan", l.Pan).Set("VY", Math.Clamp(s.VY, 0, 1)).Set("Blur", blur ? 1 : 0); if (g is not null) p.Tex("G", g); p.Draw(n); if (g is not null) Give(g); Give(c); c = n;
        }
        c = Effects(c, l.Fx, s.Time); if (l.Show > 0.999) return c; var dim = Rent(c.W, c.H); P("dim", DimS).Tex("T", c).Set("Show", l.Show).Draw(dim); Give(c); return dim;
    }
    /// <summary>The crop frame with the effects on it, so only the crop differs from the result. A clip's own picture is copied first.</summary>
    public Gl.Tex Dressed(Scene s, Gl.Tex t, bool copy, int w) { if (copy) { int cw = Math.Min(t.W, w); t = Scaled(t, cw, Math.Max(2, (int)Math.Round((double)t.H * cw / t.W))); } if (s.A is { } l) t = Effects(t, l.Fx, s.Time); return Effects(t, s.Fx, s.Time); }
    Gl.Tex Black(int w, int h) { var t = Rent(w, h); t.Clear(); return t; }

    /// <summary>Draw a whole moment. a and b are the source pictures for the two layers. Hand the result back with Give.</summary>
    public Gl.Tex Draw(Scene s, Gl.Tex? a, Gl.Tex? b, int w, int h, bool keepPre, out Gl.Tex? pre)
    {
        Trim(); pre = null; Gl.Tex? none = null; var t = s.A is not null && a is not null ? Lay(s, s.A, a, w, h, keepPre, ref pre) : Black(w, h);
        if (s.B is not null && b is not null) { var q = Lay(s, s.B, b, w, h, false, ref none); var n = Rent(w, h); P("trans", TransS).Tex("A", t).Tex("B", q).Set("Sz", w, h).Set("D", s.Dx, s.Dy).Int("K", s.Trans).Set("P", s.Prog).Draw(n); Give(t); Give(q); t = n; }
        return Effects(t, s.Fx, s.Time);
    }

    /// <summary>Where the picture, or the crop frame and its result, sit in the window.</summary>
    public static ((double x, double y, double w, double h) edit, (double x, double y, double w, double h) result) Layout(double W, double H, double editAspect, double outAspect, bool editing, bool even = false)
    {
        (double, double, double, double) Fit(double x, double y, double w, double h, double a) { double fw = Math.Min(w, h * a), fh = fw / a; return (Math.Round(x + (w - fw) / 2), Math.Round(y + (h - fh) / 2), Math.Round(fw), Math.Round(fh)); }
        if (!editing) return ((0, 0, 1, 1), Fit(0, 0, W, H, outAspect)); const double m = 22;
        if (W > H * 1.15) { double l = (W - m * 3) * (even ? 0.5 : outAspect < 1 ? 0.72 : 0.64); return (Fit(m, m, l, H - m * 2, editAspect), Fit(m * 2 + l, m, W - m * 3 - l, H - m * 2, outAspect)); }
        double t = (H - m * 3) * (even ? 0.5 : 0.6); return (Fit(m, m, W - m * 2, t, editAspect), Fit(m, m * 2 + t, W - m * 2, H - m * 3 - t, outAspect));
    }
    public void Present(Scene s, Gl.Tex result, Gl.Tex? edit, int w, int h)
    {
        var (ow, oh) = s.Out; bool ed = (s.Edit is not null || s.Before is not null) && edit is not null; var (e, r) = Layout(w, h, ed ? (double)edit!.W / edit.H : 1, (double)ow / oh, ed, s.Edit is null); if (!ed && s.Look.z != 1) { var (z, lx, ly) = s.Look; double rw = r.w * z, rh = r.h * z; r = (Math.Round(w / 2.0 - rw / 2 + lx * rw), Math.Round(h / 2.0 - rh / 2 + ly * rh), Math.Round(rw), Math.Round(rh)); }
        var p = P("present", PresentS).Tex("R", result).Set("Rs", result.W, result.H).Set("Win", w, h).Set("Rr", r.x, r.y, r.w, r.h).Set("Guide", s.Guide && s.Vertical ? 1 : 0).Set("HasE", ed ? 1 : 0); var b = s.Edit ?? CropBox.Full with { X = -9, W = 40, H = 40 };
        if (ed) p.Tex("E", edit!).Set("Es", edit!.W, edit.H); p.Set("Er", e.x, e.y, e.w, e.h).Set("Box", b.X, b.Y, b.W, b.H).Set("Ang", b.Angle).DrawWindow(w, h);
    }
    public Gl.Tex FromNv12(Gl.Tex y, Gl.Tex c) { var t = Rent(y.W, y.H); P("nv", FromNv).Tex("Y", y).Tex("C", c).Draw(t); return t; }
    public void ToNv12(Gl.Tex t, Gl.Tex y, Gl.Tex c) { if (t.W != y.W || t.H != y.H) { var n = Scaled(t, y.W, y.H); P("y", ToY).Tex("T", n).Draw(y); P("c", ToC).Tex("T", n).Set("Src", n.W, n.H).Draw(c); Give(n); } else { P("y", ToY).Tex("T", t).Draw(y); P("c", ToC).Tex("T", t).Set("Src", t.W, t.H).Draw(c); } }
    public void Dispose() { foreach (var t in _all) t.Dispose(); _all.Clear(); _free.Clear(); }
}
