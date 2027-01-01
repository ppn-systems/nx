from PIL import Image, ImageDraw, ImageFont
import glob
B='../shots/'; 
f=ImageFont.truetype(glob.glob('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf')[0],26)
for n,b in (('audit','audit-list'),('members','members-list'),('overview','overview-list'),('person','person-work'),('customers-board','customers-board-list')):
    im=[Image.open(p).convert('RGB') for p in (B+b+'-1440-light.png',n+'-1440-light.png')]
    h=900; out=Image.new('RGB',(2*1440+40,h+60),'#ffffff'); d=ImageDraw.Draw(out)
    for i,(p,t) in enumerate(zip(im,('Trước','Sau'))):
        s=p.width/1440; p=p.resize((1440,round(p.height/s))).crop((0,0,1440,h)); out.paste(p,(i*1480,60)); d.text((i*1480+16,14),t,fill='#16202b',font=f)
    d.rectangle((1440,0,1479,h+60),fill='#76818d'); out.save(f'pair-{n}.png')
im=[]
for p,t in ((B+'customers-board-list-390-light.png','Trước'),('customers-board-390-light.png','Sau'),(B+'audit-list-390-light.png','Trước'),('audit-390-light.png','Sau')):
    i=Image.open(p).convert('RGB'); im.append((i.resize((390,round(i.height*390/i.width))).crop((0,0,390,844)),t))
out=Image.new('RGB',(4*420-30,904),'#ffffff'); d=ImageDraw.Draw(out)
for k,(i,t) in enumerate(im): out.paste(i,(k*420,60)); d.text((k*420+16,14),t,fill='#16202b',font=f); k and d.rectangle((k*420-30,0,k*420-1,904),fill='#76818d')
out.save('pair-phone.png')
