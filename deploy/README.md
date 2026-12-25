# تشغيل «كتاب أفندي» على السيرفر

كل الموقع بيشتغل على سيرفر واحد، بـ 5 أجزاء جاهزة:

| الجزء | شو بيعمل |
|---|---|
| `db` | قاعدة البيانات (SQL Server 2025 Express) مع البحث السريع |
| `migrate` | بيحدّث قاعدة البيانات قبل كل تشغيل، وبعدها بيطفي |
| `api` | الموقع نفسه |
| `web` | بيستقبل الزوار وبيرسل الصفحات بسرعة |
| `backup` | نسخة احتياطية كل يوم الساعة 4 الصبح، وبينسخها على Cloudflare R2 |

---

## أولاً: الحسابات (ما بتحتاج دومين)

### 1. حساب Cloudflare
افتح حساب مجاني على cloudflare.com.

### 2. مكان النسخ الاحتياطية على R2
1. من لوحة Cloudflare: **R2 Object Storage**. ممكن يطلب منك تضيف بطاقة، بس أول 10GB مجانية.
2. **Create bucket** باسم `kitapefendi-backups`. خلّيه خاص (Private).
3. اعمل bucket تاني باسم `kitapefendi-images` للصور. هاد ما منشغّله غير بعد الدومين.
4. **Manage API tokens** ← **Create API token**:
   - الصلاحية: **Object Read & Write**
   - الـ buckets: الاتنين فوق بس
5. بيعطيك 3 قيم: **Account ID** و **Access Key ID** و **Secret Access Key**. احفظهم عندك، وبتحطهم بالخطوة 4. لا تبعتهم بالمحادثة.

### 3. استئجار السيرفر
اطلب من أي شركة استضافة تركية سيرفر بهالمواصفات:

| الشي | المطلوب |
|---|---|
| النوع | VDS أو VPS بتقنية **KVM** (مو OpenVZ، لأن Docker ما بيشتغل عليها) |
| الموقع | **إسطنبول** |
| المعالج | 4 vCPU، من نوع **x86 / AMD64** (مو ARM) |
| الذاكرة | 8 GB RAM |
| التخزين | 80 GB أو أكتر، **NVMe** |
| النظام | **Ubuntu 24.04** |
| الدخول | root مع SSH |

بعد الشراء بيبعتولك: **عنوان IP** وكلمة سر root.

---

## ثانياً: تجهيز السيرفر (مرة وحدة)

### 4. الدخول للسيرفر
من الكمبيوتر (Terminal على ماك، أو PowerShell على ويندوز):
```
ssh root@SERVER_IP
```

### 5. تجهيز النظام
```
curl -fsSL https://raw.githubusercontent.com/aymansaeid/bookstore/main/deploy/server-setup.sh -o server-setup.sh
bash server-setup.sh
```
بيثبّت Docker، وبيفعّل التحديثات الأمنية التلقائية، وبيسكّر كل المنافذ ما عدا SSH والموقع.

> إذا صار المستودع خاص، الأمر فوق ما بيشتغل. انسخ الملف من جهازك بدالها:
> `scp deploy/server-setup.sh root@SERVER_IP:`

### 6. سحب الكود (مستودع خاص)
على السيرفر:
```
ssh-keygen -t ed25519 -N "" -f ~/.ssh/github
cat ~/.ssh/github.pub
```
انسخ السطر اللي طلع، وبـ GitHub: المستودع ← **Settings** ← **Deploy keys** ← **Add deploy key**. خلّي **Allow write access** مطفية.

بعدها:
```
printf 'Host github.com\n  IdentityFile ~/.ssh/github\n' >> ~/.ssh/config
git clone git@github.com:aymansaeid/bookstore.git /opt/kitapefendi
cd /opt/kitapefendi/deploy
```

### 7. الإعدادات
```
./init-env.sh
nano .env
```
`init-env.sh` بيولّد كلمات السر والمفاتيح لحاله. عليك بس تعبّي:

| السطر | شو بتحط |
|---|---|
| `ADMIN_EMAIL` و `ADMIN_PASSWORD` | إيميل وكلمة سر حساب الأدمن الأول (12 حرف أو أكتر) |
| `MEDIATR_LICENSE_KEY` | مفتاح ترخيص MediatR |
| `R2_ACCOUNT_ID` و `R2_ACCESS_KEY_ID` و `R2_SECRET_ACCESS_KEY` | القيم من الخطوة 2 |
| `R2_BACKUP_BUCKET` | `kitapefendi-backups` |
| `EMAIL_PROVIDER` وما بعده | لحتى توصل إيميلات الطلبات للزبائن (التفاصيل جوّا الملف) |

بـ nano: بتحفظ بـ `Ctrl+O` و `Enter`، وبتطلع بـ `Ctrl+X`.

**احفظ نسخة من ملف `.env` بمكان آمن خارج السيرفر** (مدير كلمات سر مثلاً). إذا راح، بتروح معه كلمة سر قاعدة البيانات.

### 8. ترخيص ImageSharp
من جهازك (مو من السيرفر):
```
scp sixlabors.lic root@SERVER_IP:/opt/kitapefendi/deploy/secrets/
```

### 9. التشغيل
على السيرفر:
```
cd /opt/kitapefendi/deploy
docker compose up -d --build
```
أول مرة بياخد حوالي 5 إلى 10 دقايق. بعدها افتح `http://SERVER_IP` بالمتصفح، وبتشوف الموقع.

تأكد إنه كل شي شغّال:
```
docker compose ps
```
لازم تشوف `api` و `db` بحالة **healthy**، و `migrate` بحالة **Exited (0)**.

بعد أول دخول للأدمن، احذف سطر `ADMIN_PASSWORD` من `.env`.

---

## الشغل اليومي

| بدك | الأمر (من `/opt/kitapefendi/deploy`) |
|---|---|
| تنزّل آخر تحديث من GitHub | `./update.sh` (بياخد نسخة احتياطية أول) |
| تشوف إذا في مشكلة | `docker compose logs api --tail 100` |
| نسخة احتياطية هلق | `docker compose exec backup backup.sh now` |
| تشوف النسخ الموجودة | `docker compose exec backup backup.sh list` |
| ترجّع نسخة قديمة | `docker compose stop api`، بعدها `docker compose exec backup restore.sh اسم-الملف.bak.gz`، بعدها `docker compose start api` |

جرّب الاسترجاع مرة بالشهر. نسخة ما جرّبت ترجّعها ما بتعرف إذا بتنفع.

---

## لما يجهز الدومين

1. ضيف الدومين لـ Cloudflare، وغيّر الـ nameservers عند الشركة اللي شريته منها.
2. **Zero Trust** ← **Networks** ← **Tunnels** ← **Create a tunnel** (نوع Cloudflared). انسخ الـ **token**.
3. بالـ tunnel: **Public hostname** ← الدومين، والخدمة `http://web:80`.
4. بـ `.env`:
   ```
   SITE_URL=https://الدومين
   ACCESS_MODE=tunnel
   HTTP_BIND=127.0.0.1
   TUNNEL_TOKEN=التوكن
   ```
5. الصور على R2: بالـ bucket `kitapefendi-images` ← **Settings** ← **Custom Domains** ← `cdn.الدومين`. وبـ `.env`:
   ```
   FILE_STORAGE=R2
   R2_IMAGES_BUCKET=kitapefendi-images
   R2_PUBLIC_URL=https://cdn.الدومين
   ```
   إذا رفعت صور قبل هالخطوة، انقلها مرة وحدة (موجود بـ `docs/production-setup.md`).
6. شغّل:
   ```
   docker compose --profile tunnel up -d
   ufw delete allow 80/tcp
   ```
   هيك السيرفر ما بيوصله حدا غير عن طريق Cloudflare.
7. سجّل الدومين بـ Google Search Console، وابعتله `https://الدومين/sitemap.xml`.
