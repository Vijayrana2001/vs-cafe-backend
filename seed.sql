SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @cafe UNIQUEIDENTIFIER = '2DD322C7-B255-479D-8D64-752681178A45';

IF NOT EXISTS (SELECT 1 FROM Cafes WHERE Id = @cafe)
BEGIN
    RAISERROR('Cafe VS Cafe not found. Run this after the cafe exists.', 16, 1);
    RETURN;
END;

BEGIN TRANSACTION;

-- Idempotent: clear previous seed for this cafe
DELETE FROM OrderLines WHERE OrderId IN (SELECT Id FROM Orders WHERE CafeId = @cafe);
DELETE FROM Payments   WHERE OrderId IN (SELECT Id FROM Orders WHERE CafeId = @cafe);
DELETE FROM MenuItems  WHERE CafeId = @cafe;
DELETE FROM Categories WHERE CafeId = @cafe;
DELETE FROM Tables     WHERE CafeId = @cafe;
DELETE FROM HelpArticles WHERE CafeId = @cafe;

-- ---------- Cafe branding ----------
UPDATE Cafes
SET LogoUrl        = '/images/logo.png',
    CoverImageUrl  = '/images/cover.jpg',
    Description    = 'A slow-brew neighbourhood cafe serving espresso, comfort food and fresh bakes all day.',
    PromotionalText= 'Freshly roasted, quietly served.',
    IsActive       = 1
WHERE Id = @cafe;

-- ---------- Categories ----------
DECLARE @cat TABLE (Id UNIQUEIDENTIFIER, Name NVARCHAR(80), SortOrder INT);
INSERT INTO @cat VALUES
( '10000000-0000-0000-0000-000000000001', N'Hot Coffee',   1),
( '10000000-0000-0000-0000-000000000002', N'Cold Coffee',  2),
( '10000000-0000-0000-0000-000000000003', N'Tea',          3),
( '10000000-0000-0000-0000-000000000004', N'Shakes',       4),
( '10000000-0000-0000-0000-000000000005', N'Mocktails',    5),
( '10000000-0000-0000-0000-000000000006', N'Pizza',        6),
( '10000000-0000-0000-0000-000000000007', N'Pasta',        7),
( '10000000-0000-0000-0000-000000000008', N'Burgers',      8),
( '10000000-0000-0000-0000-000000000009', N'Sandwiches',   9),
( '10000000-0000-0000-0000-00000000000A', N'Starters',    10),
( '10000000-0000-0000-0000-00000000000B', N'Desserts',    11),
( '10000000-0000-0000-0000-00000000000C', N'Bakery',      12),
( '10000000-0000-0000-0000-00000000000D', N'Breakfast',   13);

INSERT INTO Categories (Id, CafeId, Name, SortOrder)
SELECT Id, @cafe, Name, SortOrder FROM @cat;

-- ---------- Menu items ----------
DECLARE @item TABLE (CategoryId UNIQUEIDENTIFIER, Name NVARCHAR(120), Description NVARCHAR(400), Price DECIMAL(18,2));
INSERT INTO @item VALUES
-- Hot Coffee
('10000000-0000-0000-0000-000000000001', N'Espresso',      N'Short, intense double shot with a thick crema.', 90),
('10000000-0000-0000-0000-000000000001', N'Americano',     N'Double espresso opened up with hot water.', 120),
('10000000-0000-0000-0000-000000000001', N'Cappuccino',    N'Espresso with steamed milk and a deep foam cap.', 150),
('10000000-0000-0000-0000-000000000001', N'Latte',         N'Smooth espresso with plenty of silky steamed milk.', 160),
-- Cold Coffee
('10000000-0000-0000-0000-000000000002', N'Cold Coffee',   N'Chilled brew poured over ice with a touch of cream.', 150),
('10000000-0000-0000-0000-000000000002', N'Iced Latte',    N'Espresso, cold milk and ice — light and refreshing.', 180),
('10000000-0000-0000-0000-000000000002', N'Frappe',        N'Blended coffee with ice cream and a whipped top.', 220),
-- Tea
('10000000-0000-0000-0000-000000000003', N'Masala Tea',    N'Assam leaves simmered with ginger and whole spices.', 60),
('10000000-0000-0000-0000-000000000003', N'Green Tea',     N'Light, grassy and gently oxidised.', 70),
('10000000-0000-0000-0000-000000000003', N'Lemon Tea',     N'Black tea brightened with fresh lemon.', 65),
-- Shakes
('10000000-0000-0000-0000-000000000004', N'Oreo Shake',    N'Crushed chocolate cookies blended thick.', 190),
('10000000-0000-0000-0000-000000000004', N'Chocolate Shake', N'Rich cocoa shake with dark chocolate chunks.', 180),
('10000000-0000-0000-0000-000000000004', N'Strawberry Shake', N'Fresh strawberries, milk and a scoop of vanilla.', 180),
-- Mocktails
('10000000-0000-0000-0000-000000000005', N'Blue Lagoon',   N'Blue curacao soda with citrus and ice.', 150),
('10000000-0000-0000-0000-000000000005', N'Mojito',        N'Muddled mint, lime and soda over crushed ice.', 140),
('10000000-0000-0000-0000-000000000005', N'Virgin Mojito', N'The classic mocktail — mint, lime, no alcohol.', 140),
-- Pizza
('10000000-0000-0000-0000-000000000006', N'Margherita',    N'Tomato, mozzarella and basil on a thin base.', 260),
('10000000-0000-0000-0000-000000000006', N'Farmhouse',     N'Loaded with peppers, onion, mushroom and olives.', 340),
('10000000-0000-0000-0000-000000000006', N'Paneer Tikka',  N'Marinated paneer, onion and tikka sauce.', 320),
-- Pasta
('10000000-0000-0000-0000-000000000007', N'Alfredo',       N'Penne in a creamy garlic parmesan sauce.', 280),
('10000000-0000-0000-0000-000000000007', N'Arrabbiata',    N'Tangy tomato sauce with chilli and herbs.', 280),
('10000000-0000-0000-0000-000000000007', N'Pink Sauce',    N'Tomato and cream blended into a rose sauce.', 290),
-- Burgers
('10000000-0000-0000-0000-000000000008', N'Veg Burger',    N'Crisp patty, lettuce and house sauce.', 150),
('10000000-0000-0000-0000-000000000008', N'Cheese Burger', N'Grilled patty with a melted cheese slice.', 170),
('10000000-0000-0000-0000-000000000008', N'Chicken Burger', N'Grilled chicken, slaw and smoky mayo.', 210),
-- Sandwiches
('10000000-0000-0000-0000-000000000009', N'Veg Grilled',   N'Vegetables and cheese, pressed till golden.', 140),
('10000000-0000-0000-0000-000000000009', N'Club Sandwich', N'Triple-decker with egg, lettuce and tomato.', 180),
('10000000-0000-0000-0000-000000000009', N'Paneer Tikka Sandwich', N'Spiced paneer in toasted bread.', 190),
-- Starters
('10000000-0000-0000-0000-00000000000A', N'French Fries',  N'Golden salted fries with a dip.', 130),
('10000000-0000-0000-0000-00000000000A', N'Garlic Bread',  N'Toasted bread with garlic butter and herbs.', 150),
('10000000-0000-0000-0000-00000000000A', N'Nachos',        N'Crisp chips with salsa, cheese and jalapenos.', 170),
-- Desserts
('10000000-0000-0000-0000-00000000000B', N'Brownie',       N'Dense chocolate brownie, served warm.', 160),
('10000000-0000-0000-0000-00000000000B', N'Cheesecake',    N'Baked vanilla cheesecake on a biscuit base.', 220),
('10000000-0000-0000-0000-00000000000B', N'Waffles',       N'Belgian waffles with fruit and cream.', 190),
-- Bakery
('10000000-0000-0000-0000-00000000000C', N'Croissant',     N'Buttery, flaky and baked fresh daily.', 120),
('10000000-0000-0000-0000-00000000000C', N'Muffins',       N'Soft domed muffin, changing flavour daily.', 110),
('10000000-0000-0000-0000-00000000000C', N'Donuts',        N'Glazed ring donut, fried to order.', 90),
('10000000-0000-0000-0000-00000000000C', N'Pastries',      N'Flaky fruit or cream filled pastry.', 130),
-- Breakfast
('10000000-0000-0000-0000-00000000000D', N'Pancakes',      N'Stack of pancakes with maple syrup.', 210),
('10000000-0000-0000-0000-00000000000D', N'Omelette',      N'Three-egg omelette with your choice of filling.', 140),
('10000000-0000-0000-0000-00000000000D', N'English Breakfast', N'Eggs, beans, toast, tomato and sausage.', 290);

DECLARE @seq INT = 0;
DECLARE @itemIds TABLE (Seq INT, Id UNIQUEIDENTIFIER, CategoryId UNIQUEIDENTIFIER, Name NVARCHAR(120), Description NVARCHAR(400), Price DECIMAL(18,2));

DECLARE cat_cursor CURSOR LOCAL FAST_FORWARD FOR
    SELECT CategoryId, Name, Description, Price FROM @item ORDER BY CategoryId, Name;
DECLARE @cId UNIQUEIDENTIFIER, @n NVARCHAR(120), @d NVARCHAR(400), @p DECIMAL(18,2);

OPEN cat_cursor;
FETCH NEXT FROM cat_cursor INTO @cId, @n, @d, @p;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @seq = @seq + 1;
    INSERT INTO @itemIds VALUES (@seq, NEWID(), @cId, @n, @d, @p);
    FETCH NEXT FROM cat_cursor INTO @cId, @n, @d, @p;
END
CLOSE cat_cursor;
DEALLOCATE cat_cursor;

INSERT INTO MenuItems (Id, CafeId, CategoryId, Name, Description, Price, ImageUrl, IsAvailable)
SELECT Id, @cafe, CategoryId, Name, Description, Price, NULL, 1 FROM @itemIds;

UPDATE m
SET ImageUrl = images.ImageUrl
FROM MenuItems m
JOIN (VALUES
    (N'Americano',              '/images/americano.jpg'),
    (N'Cappuccino',             '/images/cappuccino.jpg'),
    (N'Espresso',               '/images/espresso.jpg'),
    (N'Latte',                  '/images/latte.jpg'),
    (N'Cold Coffee',            '/images/cold-coffee.jpg'),
    (N'Frappe',                 '/images/frappe.jpg'),
    (N'Iced Latte',             '/images/iced-latte.jpg'),
    (N'Green Tea',              '/images/green-tea.jpg'),
    (N'Lemon Tea',              '/images/lemon-tea.jpg'),
    (N'Masala Tea',             '/images/masala-tea.jpg'),
    (N'Chocolate Shake',        '/images/chocolate-shake.jpg'),
    (N'Oreo Shake',             '/images/oreo-shake.jpg'),
    (N'Strawberry Shake',       '/images/strawberry-shake.jpg'),
    (N'Blue Lagoon',            '/images/blue-lagoon.jpg'),
    (N'Mojito',                 '/images/mojito.jpg'),
    (N'Virgin Mojito',          '/images/virgin-mojito.jpg'),
    (N'Margherita',             '/images/pizza.jpg'),
    (N'Farmhouse',              '/images/farmhouse.jpg'),
    (N'Paneer Tikka',           '/images/paneer-tikka-pizza.jpg'),
    (N'Alfredo',                '/images/alfredo.jpg'),
    (N'Arrabbiata',             '/images/arrabbiata.jpg'),
    (N'Pink Sauce',             '/images/pink-sauce.jpg'),
    (N'Cheese Burger',          '/images/cheese-burger.jpg'),
    (N'Chicken Burger',         '/images/chicken-burger.jpg'),
    (N'Veg Burger',             '/images/veg-burger.jpg'),
    (N'Club Sandwich',          '/images/club-sandwich.jpg'),
    (N'Paneer Tikka Sandwich',  '/images/paneer-tikka-sandwich.jpg'),
    (N'Veg Grilled',            '/images/veg-grilled.jpg'),
    (N'French Fries',           '/images/french-fries.jpg'),
    (N'Garlic Bread',           '/images/garlic-bread.jpg'),
    (N'Nachos',                 '/images/nachos.jpg'),
    (N'Brownie',                '/images/brownie.jpg'),
    (N'Cheesecake',             '/images/cheesecake.jpg'),
    (N'Waffles',                '/images/waffles.jpg'),
    (N'Croissant',              '/images/croissant.jpg'),
    (N'Donuts',                 '/images/donuts.jpg'),
    (N'Muffins',                '/images/muffins.jpg'),
    (N'Pastries',               '/images/pastries.jpg'),
    (N'English Breakfast',      '/images/english-breakfast.jpg'),
    (N'Omelette',               '/images/omelette.jpg'),
    (N'Pancakes',               '/images/pancakes.jpg')
) AS images(Name, ImageUrl) ON images.Name = m.Name
WHERE m.CafeId = @cafe;

-- ---------- Tables (QR ordering) ----------
DECLARE @tbl TABLE (Number INT, Code NVARCHAR(80));
INSERT INTO @tbl VALUES
(1, N'T01'), (2, N'T02'), (3, N'T03'), (4, N'T04'), (5, N'T05'), (6, N'T06'),
(7, N'T07'), (8, N'T08'), (9, N'T09'), (10, N'T10'), (11, N'T11'), (12, N'T12');

INSERT INTO Tables (Id, CafeId, Code, Number, IsActive)
SELECT NEWID(), @cafe, Code, Number, 1
FROM @tbl;

-- ---------- Help articles (chatbot knowledge fallback) ----------
DECLARE @help TABLE (SortOrder INT, Question NVARCHAR(200), Answer NVARCHAR(1200));
INSERT INTO @help VALUES
(1,  N'How do I place an order?', N'Open the menu, add items to your bag, then go to checkout. Choose Razorpay or Stripe to pay, and you will get an order number straight away.'),
(2,  N'Which payment methods do you accept?', N'Both Razorpay and Stripe are supported — UPI, cards and netbanking are available at checkout.'),
(3,  N'How do I track my order?', N'After checkout your order page updates live. You will see it move from Backend to Preparing to Ready, with an ETA.'),
(4,  N'How does table QR ordering work?', N'Scan the QR code on your table — it opens the order screen with your table already filled in. Just add items and pay.'),
(5,  N'Can I order without a table?', N'Yes. Choose takeaway at checkout if you are not sitting at a table.'),
(6,  N'How long does an order take?', N'Most orders are ready in 10 to 20 minutes. The live tracker shows the exact ETA the kitchen sets.'),
(7,  N'Do you have vegetarian options?', N'The menu lists every item we serve. For ingredient or dietary questions, please ask the cafe team directly.'),
(8,  N'What if my payment fails?', N'Your order stays in PaymentFailed. You can retry from the order page — nothing is charged twice.');

INSERT INTO HelpArticles (Id, CafeId, Question, Answer, IsPublished, SortOrder)
SELECT NEWID(), @cafe, Question, Answer, 1, SortOrder
FROM @help;

COMMIT TRANSACTION;

SELECT 'categories' AS what, COUNT(*) AS n FROM Categories WHERE CafeId = @cafe
UNION ALL SELECT 'menu_items', COUNT(*) FROM MenuItems WHERE CafeId = @cafe
UNION ALL SELECT 'tables', COUNT(*) FROM Tables WHERE CafeId = @cafe
UNION ALL SELECT 'help_articles', COUNT(*) FROM HelpArticles WHERE CafeId = @cafe;
