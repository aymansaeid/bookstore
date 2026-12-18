using BookStore.Domain.Legal;

namespace BookStore.Application.Legal;

/// The standard pre-information form and distance sales contract in the
/// store's three languages, as templates ({{Placeholders}} are filled per
/// order). A starting point drafted for a Turkish online bookshop under Law
/// No. 6502 and the Distance Contracts Regulation: have a lawyer review them,
/// then edit them as new versions from the admin's legal texts page.
public static class StandardLegalTexts
{
    public const string Version = "2026-12";

    public sealed record Text(LegalDocumentType Type, string Language, string Title, string Body);

    public static IReadOnlyList<Text> All { get; } =
    [
        new(LegalDocumentType.PreInformationForm, "tr", "Ön Bilgilendirme Formu", PreInformationTr),
        new(LegalDocumentType.DistanceSalesContract, "tr", "Mesafeli Satış Sözleşmesi", ContractTr),
        new(LegalDocumentType.PreInformationForm, "en", "Pre-Information Form", PreInformationEn),
        new(LegalDocumentType.DistanceSalesContract, "en", "Distance Sales Contract", ContractEn),
        new(LegalDocumentType.PreInformationForm, "ar", "نموذج المعلومات المسبقة", PreInformationAr),
        new(LegalDocumentType.DistanceSalesContract, "ar", "عقد البيع عن بُعد", ContractAr),
    ];

    // ───────────────────────────── Türkçe ─────────────────────────────

    private const string PartiesTr = """
        ### Satıcı

        - **Unvan:** {{SellerName}}
        - **Adres:** {{SellerAddress}}
        - **Telefon:** {{SellerPhone}}
        - **E-posta:** {{SellerEmail}}
        - **KEP adresi:** {{SellerKep}}
        - **Vergi dairesi / numarası:** {{SellerTaxOffice}} / {{SellerTaxNumber}}
        - **MERSİS numarası:** {{SellerMersis}}

        ### Alıcı

        - **Ad soyad:** {{CustomerName}}
        - **E-posta:** {{CustomerEmail}}
        - **Telefon:** {{CustomerPhone}}
        - **Teslimat adresi:** {{DeliveryAddress}}
        """;

    private const string ProductsTr = """
        **Sipariş numarası:** {{OrderNumber}} · **Sipariş tarihi:** {{OrderDate}}

        {{ItemsTable}}

        | Kalem | Tutar |
        |---|---|
        | Ürünler toplamı | {{Subtotal}} |
        | İndirim | {{Discount}} |
        | Kargo ({{ShippingMethod}}) | {{Shipping}} |
        | Hediye paketi | {{GiftWrap}} |
        | **Ödenecek toplam** | **{{Total}}** |

        Fiyatlara tüm vergiler dahildir.
        """;

    private const string PaymentTr = """
        Ödeme, siparişte seçilen yöntemle yapılır:

        - **Banka havalesi / EFT:** Tutar, sipariş onayında bildirilen hesaba ve bildirilen süre içinde gönderilir; havale açıklamasına sipariş numarası yazılır. Süresi içinde ödenmeyen sipariş kendiliğinden iptal edilir ve ürünler yeniden satışa açılır.
        - **Kapıda ödeme (yalnızca Türkiye içi):** Tutar, teslimat sırasında kargo görevlisine nakit ödenir. Satıcı, siparişi göndermeden önce Alıcı'yı arayarak onay alır.
        """;

    private const string DeliveryTr = """
        - Ürünler, Alıcı'nın bildirdiği teslimat adresine {{ShippingMethod}} ile gönderilir.
        - Teslimat, havale ile ödemede ödemenin Satıcı'nın hesabına geçmesinden, kapıda ödemede siparişin telefonla onaylanmasından itibaren **en geç 30 gün** içinde yapılır.
        - Türkiye dışındaki teslimatlarda varış ülkesinin gümrük vergisi, harç ve benzeri masrafları Alıcı'ya aittir.
        - Alıcı, teslim aldığı paketi kontrol etmeli; hasarlı paketi kargo görevlisine tutanak tutturarak teslim almalı veya teslim almamalıdır.
        """;

    private const string WithdrawalTr = """
        > Alıcı, ürünü teslim aldığı günden itibaren **{{WithdrawalDays}} gün** içinde hiçbir gerekçe göstermeden ve cezai şart ödemeden sözleşmeden cayabilir.

        - Cayma bildirimi, süre içinde Satıcı'ya yazılı olarak, {{SellerEmail}} adresine e-posta ile veya sitedeki sipariş sayfasından iletilir.
        - Alıcı, cayma bildiriminden itibaren 10 gün içinde ürünü Satıcı'ya geri gönderir. Satıcı'nın anlaşmalı kargo şirketiyle yapılan iade gönderiminin bedeli Satıcı'ya aittir.
        - Satıcı, cayma bildiriminin kendisine ulaşmasından itibaren 14 gün içinde, teslimat masrafı dahil tahsil edilen tüm tutarı iade eder. Havale ve kapıda ödemelerde iade, Alıcı'nın bildirdiği IBAN'a yapılır.
        - Ürünün olağan kullanımı dışında kullanılmasından kaynaklanan değer kaybından Alıcı sorumludur.
        - Basılı kitaplarda cayma hakkı geçerlidir. Mevzuat gereği gazete ve dergi gibi süreli yayınlarda ve Alıcı'nın isteğiyle kişiye özel hazırlanan ürünlerde cayma hakkı kullanılamaz.
        """;

    private const string DisputesTr = """
        - Şikâyet ve talepler {{SellerPhone}} veya {{SellerEmail}} üzerinden Satıcı'ya iletilebilir.
        - Uyuşmazlıklarda, Ticaret Bakanlığı'nca her yıl ilan edilen parasal sınırlar içinde Alıcı'nın yerleşim yerindeki veya işlemin yapıldığı yerdeki **Tüketici Hakem Heyetleri**, bu sınırların üzerinde **Tüketici Mahkemeleri** yetkilidir.
        """;

    private const string PreInformationTr = $"""
        6502 sayılı Tüketicinin Korunması Hakkında Kanun ve Mesafeli Sözleşmeler Yönetmeliği uyarınca, siparişinizi onaylamadan önce bilmeniz gerekenler:

        ## 1. Taraflar

        {PartiesTr}

        ## 2. Ürünler ve fiyat

        {ProductsTr}

        ## 3. Ödeme

        {PaymentTr}

        ## 4. Teslimat

        {DeliveryTr}

        ## 5. Cayma hakkı

        {WithdrawalTr}

        ## 6. Şikâyet ve uyuşmazlıklar

        {DisputesTr}

        ## 7. Kişisel veriler

        Alıcı'nın kişisel verileri, sitede yayımlanan Gizlilik Politikası ve KVKK Aydınlatma Metni'ne uygun olarak siparişin yerine getirilmesi amacıyla işlenir.

        Bu form, sözleşme kurulmadan önce Alıcı'ya elektronik ortamda sunulmuş ve sipariş kaydıyla birlikte saklanmaktadır.
        """;

    private const string ContractTr = $"""
        ## Madde 1 – Taraflar

        {PartiesTr}

        ## Madde 2 – Konu

        Bu sözleşmenin konusu, Alıcı'nın Satıcı'ya ait internet sitesi üzerinden elektronik ortamda sipariş verdiği, aşağıda nitelikleri ve satış fiyatı belirtilen ürünlerin satışı ve teslimine ilişkin olarak, 6502 sayılı Tüketicinin Korunması Hakkında Kanun ve Mesafeli Sözleşmeler Yönetmeliği uyarınca tarafların hak ve yükümlülüklerinin belirlenmesidir.

        ## Madde 3 – Ürünler ve fiyat

        {ProductsTr}

        ## Madde 4 – Ödeme

        {PaymentTr}

        ## Madde 5 – Teslimat

        {DeliveryTr}

        ## Madde 6 – Cayma hakkı

        {WithdrawalTr}

        ## Madde 7 – Tarafların yükümlülükleri

        - Satıcı, ürünü sağlam, eksiksiz ve siparişte belirtilen niteliklere uygun olarak teslim eder.
        - Ürün ayıplı çıkarsa Alıcı, 6502 sayılı Kanun'un 11. maddesindeki seçimlik haklarını (sözleşmeden dönme, bedel indirimi, ücretsiz onarım veya ayıpsız misliyle değişim) kullanabilir.
        - Ürünün tedarik edilememesi veya teslimin imkânsızlaşması halinde Satıcı, durumu öğrendiği tarihten itibaren 3 gün içinde Alıcı'ya bildirir ve tahsil edilen tutarı en geç 14 gün içinde iade eder.
        - Alıcı, sipariş sırasında verdiği bilgilerin doğru ve güncel olduğunu kabul eder.

        ## Madde 8 – Uyuşmazlıklar

        {DisputesTr}

        ## Madde 9 – Yürürlük

        Alıcı, Ön Bilgilendirme Formu'nu okuyup bilgi sahibi olduğunu ve bu sözleşmeyi elektronik ortamda onayladığını kabul eder. Sözleşme, siparişin tamamlanmasıyla yürürlüğe girer; bir örneği sipariş kaydında saklanır ve Alıcı'nın e-posta adresine gönderilir.
        """;

    // ───────────────────────────── English ─────────────────────────────

    private const string PartiesEn = """
        ### Seller

        - **Company name:** {{SellerName}}
        - **Address:** {{SellerAddress}}
        - **Phone:** {{SellerPhone}}
        - **Email:** {{SellerEmail}}
        - **KEP (registered email) address:** {{SellerKep}}
        - **Tax office / number:** {{SellerTaxOffice}} / {{SellerTaxNumber}}
        - **MERSİS number:** {{SellerMersis}}

        ### Buyer

        - **Name:** {{CustomerName}}
        - **Email:** {{CustomerEmail}}
        - **Phone:** {{CustomerPhone}}
        - **Delivery address:** {{DeliveryAddress}}
        """;

    private const string ProductsEn = """
        **Order number:** {{OrderNumber}} · **Order date:** {{OrderDate}}

        {{ItemsTable}}

        | Item | Amount |
        |---|---|
        | Books | {{Subtotal}} |
        | Discount | {{Discount}} |
        | Shipping ({{ShippingMethod}}) | {{Shipping}} |
        | Gift wrap | {{GiftWrap}} |
        | **Total payable** | **{{Total}}** |

        All prices include all taxes.
        """;

    private const string PaymentEn = """
        Payment is made by the method chosen in the order:

        - **Bank transfer (IBAN):** The amount is sent to the account and within the time stated in the order confirmation, with the order number in the transfer description. An order not paid in time is cancelled automatically and the books are released for sale.
        - **Cash on delivery (Türkiye only):** The amount is paid in cash to the courier on delivery. The Seller calls the Buyer to confirm the order before shipping it.
        """;

    private const string DeliveryEn = """
        - The books are sent to the delivery address given by the Buyer, via {{ShippingMethod}}.
        - Delivery is made **within 30 days at the latest**, counted from the date the transfer reaches the Seller's account or, for cash on delivery, from the date the order is confirmed by phone.
        - For deliveries outside Türkiye, any customs duties, taxes and charges of the destination country are paid by the Buyer.
        - The Buyer should check the parcel on delivery and refuse a damaged parcel, or accept it only with a damage report signed by the courier.
        """;

    private const string WithdrawalEn = """
        > The Buyer may withdraw from this contract within **{{WithdrawalDays}} days** of receiving the books, without giving any reason and without paying any penalty.

        - The withdrawal notice is sent to the Seller in writing within that period, by email to {{SellerEmail}} or from the order page on the website.
        - The Buyer sends the books back within 10 days of the withdrawal notice. Returns sent with the Seller's contracted carrier are at the Seller's expense.
        - The Seller refunds everything paid, including the delivery cost, within 14 days of receiving the withdrawal notice. For bank transfer and cash on delivery orders, the refund is made to the IBAN the Buyer provides.
        - The Buyer is responsible for any loss of value caused by using the books beyond normal handling.
        - The right of withdrawal applies to printed books. By law it does not apply to periodicals such as newspapers and magazines, or to goods made to the Buyer's personal specifications.
        """;

    private const string DisputesEn = """
        - Complaints and requests can be sent to the Seller at {{SellerPhone}} or {{SellerEmail}}.
        - Disputes are heard by the **Consumer Arbitration Committees** of the Buyer's place of residence or of the place of the transaction, within the monetary limits announced each year by the Ministry of Trade, and above those limits by the **Consumer Courts**.
        """;

    private const string PreInformationEn = $"""
        Under Turkish Consumer Protection Law No. 6502 and the Distance Contracts Regulation, this is what you need to know before confirming your order.

        ## 1. Parties

        {PartiesEn}

        ## 2. Books and price

        {ProductsEn}

        ## 3. Payment

        {PaymentEn}

        ## 4. Delivery

        {DeliveryEn}

        ## 5. Right of withdrawal

        {WithdrawalEn}

        ## 6. Complaints and disputes

        {DisputesEn}

        ## 7. Personal data

        The Buyer's personal data is processed to fulfil the order, in line with the Privacy Policy published on the website.

        This form was presented to the Buyer electronically before the contract was concluded and is kept with the order record.
        """;

    private const string ContractEn = $"""
        ## Article 1 – Parties

        {PartiesEn}

        ## Article 2 – Subject

        This contract sets out the rights and obligations of the parties, under Turkish Consumer Protection Law No. 6502 and the Distance Contracts Regulation, for the sale and delivery of the books described below, ordered electronically by the Buyer on the Seller's website.

        ## Article 3 – Books and price

        {ProductsEn}

        ## Article 4 – Payment

        {PaymentEn}

        ## Article 5 – Delivery

        {DeliveryEn}

        ## Article 6 – Right of withdrawal

        {WithdrawalEn}

        ## Article 7 – Obligations of the parties

        - The Seller delivers the books intact, complete and as described in the order.
        - If a book is defective, the Buyer may use the remedies in Article 11 of Law No. 6502: withdrawing from the contract, a price reduction, free repair, or replacement with a non-defective copy.
        - If a book cannot be supplied or delivery becomes impossible, the Seller informs the Buyer within 3 days of learning of it and refunds the amount paid within 14 days at the latest.
        - The Buyer confirms that the information given in the order is correct and up to date.

        ## Article 8 – Disputes

        {DisputesEn}

        ## Article 9 – Entry into force

        The Buyer confirms having read the Pre-Information Form and accepts this contract electronically. The contract takes effect when the order is completed; a copy is kept with the order record and sent to the Buyer's email address.
        """;

    // ───────────────────────────── العربية ─────────────────────────────

    private const string PartiesAr = """
        ### البائع

        - **الاسم التجاري:** {{SellerName}}
        - **العنوان:** {{SellerAddress}}
        - **الهاتف:** {{SellerPhone}}
        - **البريد الإلكتروني:** {{SellerEmail}}
        - **عنوان البريد المسجّل (KEP):** {{SellerKep}}
        - **دائرة الضرائب / الرقم الضريبي:** {{SellerTaxOffice}} / {{SellerTaxNumber}}
        - **رقم MERSİS:** {{SellerMersis}}

        ### المشتري

        - **الاسم:** {{CustomerName}}
        - **البريد الإلكتروني:** {{CustomerEmail}}
        - **الهاتف:** {{CustomerPhone}}
        - **عنوان التوصيل:** {{DeliveryAddress}}
        """;

    private const string ProductsAr = """
        **رقم الطلب:** {{OrderNumber}} · **تاريخ الطلب:** {{OrderDate}}

        {{ItemsTable}}

        | البند | المبلغ |
        |---|---|
        | مجموع الكتب | {{Subtotal}} |
        | الخصم | {{Discount}} |
        | الشحن ({{ShippingMethod}}) | {{Shipping}} |
        | تغليف الهدية | {{GiftWrap}} |
        | **الإجمالي المستحق** | **{{Total}}** |

        الأسعار شاملة لجميع الضرائب.
        """;

    private const string PaymentAr = """
        يتم الدفع بالطريقة المختارة عند الطلب:

        - **التحويل البنكي (IBAN):** يُحوَّل المبلغ إلى الحساب وخلال المهلة المذكورة في تأكيد الطلب، مع كتابة رقم الطلب في وصف التحويل. ويُلغى الطلب تلقائياً إن لم يُدفع خلال المهلة، وتعود الكتب إلى البيع.
        - **الدفع عند الاستلام (داخل تركيا فقط):** يُدفع المبلغ نقداً لمندوب الشحن عند التسليم، ويتصل البائع بالمشتري لتأكيد الطلب قبل شحنه.
        """;

    private const string DeliveryAr = """
        - تُرسل الكتب إلى عنوان التوصيل الذي حدده المشتري عبر {{ShippingMethod}}.
        - يتم التسليم **خلال ٣٠ يوماً كحد أقصى**، تبدأ من وصول التحويل إلى حساب البائع، أو من تأكيد الطلب هاتفياً في حال الدفع عند الاستلام.
        - في الشحن إلى خارج تركيا، يتحمّل المشتري الرسوم الجمركية والضرائب ورسوم بلد الوصول.
        - على المشتري فحص الطرد عند الاستلام، ورفض الطرد التالف أو استلامه مع محضر يوقّعه مندوب الشحن.
        """;

    private const string WithdrawalAr = """
        > يحق للمشتري العدول عن هذا العقد خلال **{{WithdrawalDays}} يوماً** من تاريخ استلام الكتب، دون إبداء أي سبب ودون دفع أي غرامة.

        - يُرسَل إشعار العدول كتابةً إلى البائع خلال هذه المدة، بالبريد الإلكتروني إلى {{SellerEmail}} أو من صفحة الطلب في الموقع.
        - يعيد المشتري الكتب إلى البائع خلال ١٠ أيام من إشعار العدول، وتكون تكلفة الإرجاع عبر شركة الشحن المتعاقد معها البائع على البائع.
        - يردّ البائع كامل المبلغ المدفوع، بما فيه تكلفة التوصيل، خلال ١٤ يوماً من وصول إشعار العدول إليه. وفي التحويل البنكي والدفع عند الاستلام يُردّ المبلغ إلى رقم IBAN الذي يحدده المشتري.
        - يتحمّل المشتري نقص قيمة الكتب الناتج عن استعمالها بما يتجاوز الفحص المعتاد.
        - حق العدول سارٍ على الكتب المطبوعة، ولا يسري قانوناً على الدوريات كالصحف والمجلات، ولا على المنتجات المُعدّة خصيصاً بطلب المشتري.
        """;

    private const string DisputesAr = """
        - يمكن إرسال الشكاوى والطلبات إلى البائع عبر {{SellerPhone}} أو {{SellerEmail}}.
        - تختص بالنزاعات **هيئات التحكيم الاستهلاكية** في محل إقامة المشتري أو مكان إجراء المعاملة ضمن الحدود المالية التي تعلنها وزارة التجارة سنوياً، و**محاكم المستهلك** فيما يتجاوز هذه الحدود.
        """;

    private const string PreInformationAr = $"""
        وفقاً لقانون حماية المستهلك التركي رقم ٦٥٠٢ ولائحة العقود عن بُعد، إليك ما ينبغي أن تعرفه قبل تأكيد طلبك:

        ## ١. الأطراف

        {PartiesAr}

        ## ٢. الكتب والسعر

        {ProductsAr}

        ## ٣. الدفع

        {PaymentAr}

        ## ٤. التوصيل

        {DeliveryAr}

        ## ٥. حق العدول

        {WithdrawalAr}

        ## ٦. الشكاوى والنزاعات

        {DisputesAr}

        ## ٧. البيانات الشخصية

        تُعالَج البيانات الشخصية للمشتري لغرض تنفيذ الطلب، وفقاً لسياسة الخصوصية المنشورة في الموقع.

        عُرض هذا النموذج على المشتري إلكترونياً قبل إبرام العقد، ويُحفظ مع سجل الطلب.
        """;

    private const string ContractAr = $"""
        ## المادة ١ – الأطراف

        {PartiesAr}

        ## المادة ٢ – موضوع العقد

        يحدد هذا العقد حقوق الطرفين والتزاماتهما، وفقاً لقانون حماية المستهلك التركي رقم ٦٥٠٢ ولائحة العقود عن بُعد، في بيع الكتب المبيّنة أدناه وتسليمها، والتي طلبها المشتري إلكترونياً عبر موقع البائع.

        ## المادة ٣ – الكتب والسعر

        {ProductsAr}

        ## المادة ٤ – الدفع

        {PaymentAr}

        ## المادة ٥ – التوصيل

        {DeliveryAr}

        ## المادة ٦ – حق العدول

        {WithdrawalAr}

        ## المادة ٧ – التزامات الطرفين

        - يسلّم البائع الكتب سليمة وكاملة ومطابقة لما ورد في الطلب.
        - إذا ظهر عيب في الكتاب، فللمشتري الخيارات الواردة في المادة ١١ من القانون رقم ٦٥٠٢: فسخ العقد، أو تخفيض الثمن، أو الإصلاح المجاني، أو الاستبدال بنسخة سليمة.
        - إذا تعذّر توفير الكتاب أو استحال التسليم، يُبلغ البائع المشتري خلال ٣ أيام من علمه بذلك، ويردّ المبلغ المدفوع خلال ١٤ يوماً كحد أقصى.
        - يقرّ المشتري بصحة البيانات التي أدخلها في الطلب وحداثتها.

        ## المادة ٨ – النزاعات

        {DisputesAr}

        ## المادة ٩ – النفاذ

        يقرّ المشتري بأنه اطّلع على نموذج المعلومات المسبقة، ويوافق على هذا العقد إلكترونياً. ويسري العقد بإتمام الطلب، وتُحفظ نسخة منه مع سجل الطلب وتُرسل إلى بريد المشتري الإلكتروني.
        """;
}
