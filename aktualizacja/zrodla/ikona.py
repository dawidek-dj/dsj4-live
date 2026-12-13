from PIL import Image, ImageDraw
S=1024
bg=Image.new("RGBA",(S,S)); g=ImageDraw.Draw(bg)
for y in range(S):
    t=y/S; g.line([(0,y),(S,y)],fill=(int(40+10*t),int(120-60*t),int(230-70*t),255))
# zeskok skoczni: jasny luk w rogu
g.ellipse([-500,700,1100,1700],fill=(120,170,240,255))
g.ellipse([-500,760,1100,1760],fill=(235,242,255,255))
W=(255,255,255,255)
# narty w V (tyly razem, czubki rozchylone do przodu)
g.line([(220,650),(890,470)],fill=W,width=36)
g.line([(220,650),(840,300)],fill=W,width=36)
# skoczek: tulow prawie rownolegle do nart
g.line([(400,470),(640,300)],fill=W,width=92)
g.ellipse([640,190,760,310],fill=W)                 # glowa
g.line([(400,470),(340,590)],fill=W,width=64)       # nogi do nart
g.line([(560,370),(400,410)],fill=W,width=32)       # reka wzdluz ciala
# kropka LIVE
g.ellipse([700,630,900,830],fill=(232,36,48,255),outline=W,width=30)
mask=Image.new("L",(S,S),0); ImageDraw.Draw(mask).rounded_rectangle([24,24,S-24,S-24],radius=210,fill=255)
im=Image.new("RGBA",(S,S),(0,0,0,0)); im.paste(bg,(0,0),mask)
im.save("ikona-1024.png")
im.save("DSJ4-Live.ico",sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
im.resize((256,256),Image.LANCZOS).save("podglad-256.png")
im.resize((32,32),Image.LANCZOS).resize((128,128),Image.NEAREST).save("podglad-32.png")
