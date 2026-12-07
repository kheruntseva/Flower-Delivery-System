namespace FlowerDelivery.Server;

public static class DbSchema
{
    public const string Sql = """
        CREATE TABLE IF NOT EXISTS customers (
            id SERIAL PRIMARY KEY,
            full_name TEXT NOT NULL,
            phone TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS bouquets (
            id SERIAL PRIMARY KEY,
            name TEXT NOT NULL,
            flowers TEXT NOT NULL,
            price NUMERIC(10,2) NOT NULL CHECK (price > 0),
            ribbon_color TEXT NOT NULL DEFAULT 'White',
            card_text TEXT
        );
        CREATE TABLE IF NOT EXISTS florists (
            id SERIAL PRIMARY KEY,
            full_name TEXT NOT NULL,
            is_available BOOLEAN NOT NULL DEFAULT TRUE
        );
        CREATE TABLE IF NOT EXISTS orders (
            id SERIAL PRIMARY KEY,
            customer_id INTEGER NOT NULL REFERENCES customers(id),
            bouquet_id INTEGER NOT NULL REFERENCES bouquets(id),
            florist_id INTEGER REFERENCES florists(id),
            status TEXT NOT NULL,
            created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );
        CREATE TABLE IF NOT EXISTS deliveries (
            id SERIAL PRIMARY KEY,
            order_id INTEGER NOT NULL UNIQUE REFERENCES orders(id),
            address TEXT NOT NULL,
            delivery_date DATE NOT NULL
        );
        CREATE TABLE IF NOT EXISTS stock (
            id SERIAL PRIMARY KEY,
            name TEXT NOT NULL UNIQUE,
            quantity INTEGER NOT NULL CHECK (quantity >= 0)
        );
        INSERT INTO stock(name, quantity) VALUES ('bouquet', 1)
            ON CONFLICT (name) DO NOTHING;
        INSERT INTO stock(name, quantity) VALUES ('rose', 5)
            ON CONFLICT (name) DO NOTHING;
        INSERT INTO stock(name, quantity) VALUES ('tulip', 3)
            ON CONFLICT (name) DO NOTHING;
        INSERT INTO florists(full_name)
            SELECT name FROM (VALUES ('Anna Petrova'), ('Maria Ivanova'), ('Olga Smirnova')) AS names(name)
            WHERE NOT EXISTS (SELECT 1 FROM florists f WHERE f.full_name = names.name);
        """;
}