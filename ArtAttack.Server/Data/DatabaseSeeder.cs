using ArtAttack.Server.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace ArtAttack.Server.Data;

public static class DatabaseSeeder
{
    private static readonly Dictionary<string, (string Description, string[] Prompts)> SeedCatalog = new()
    {
        ["Animals"] = (
            "Wild creatures, pets, and absurd wildlife",
            new[]
            {
                "A cat working a 9-to-5 office job",
                "Octopus playing a drum kit",
                "Capybara relaxing in a hot spring",
                "T-Rex trying to make a bed",
                "Penguin surfing a giant wave",
                "Corgi riding a skateboard",
                "Owl with glasses reading a thick book",
                "Frog wizard casting a spell",
                "Shiba Inu running a ramen shop",
                "Bear riding a tiny unicycle",
                "Flamingo practicing karate",
                "Hedgehog delivering mail on a scooter",
                "Racoon chef flipping pancakes",
                "Goldfish piloting a submarine",
                "Giraffe trying to fit into a sports car",
                "Duck wearing a tiny raincoat",
                "Squirrel conducting a symphony orchestra",
                "Llama wearing vintage headphones"
            }
        ),
        ["Fantasy"] = (
            "Dragons, magic, enchanted worlds, and quests",
            new[]
            {
                "Dragon sipping an iced latte",
                "Floating castle above the clouds",
                "Knight battling a giant rubber duck",
                "Glowing mushroom village at night",
                "Phoenix rising from a tiny campfire",
                "Wizard's chaotic potion laboratory",
                "Mermaid DJ at an underwater party",
                "Goblin hoarding shiny golden spoons",
                "Crystal sword stuck in a vending machine",
                "Fairy running a midnight bakery",
                "Giant turtle carrying a medieval town",
                "Ghost trying to walk a phantom dog",
                "Griffin stuck in a tree",
                "Ancient golem watering tiny flowers",
                "Enchanted mirror showing another world",
                "Witch flying on a vacuum cleaner",
                "Unicorn barista making latte art",
                "Portal opening inside a bedroom closet"
            }
        ),
        ["Sci-Fi"] = (
            "Space exploration, robots, neon futures, and aliens",
            new[]
            {
                "Alien walking a robot dog",
                "Cyberpunk neon ramen stall",
                "Astronaut fishing on the moon",
                "Time machine disguised as a toaster",
                "UFO abducting a giant slice of pizza",
                "Robot learning how to paint",
                "Space whale swimming past Saturn",
                "Flying car stuck in sky traffic",
                "Android adopting a stray kitten",
                "Martian greenhouse full of earth plants",
                "Spaceship parked at a drive-thru",
                "Cyborg playing acoustic guitar",
                "Hologram concert in zero gravity",
                "Tiny rover discovering a glowing crystal",
                "Subway station built on an asteroid",
                "Laser cat defending a space station",
                "Mech suit doing grocery shopping",
                "Black hole swirling inside a teacup"
            }
        ),
        ["Food & Drinks"] = (
            "Culinary towers, café vibes, and snack adventures",
            new[]
            {
                "Five-story ultimate burger tower",
                "Boba tea with cute faces on the pearls",
                "Ramen bowl as a tiny swimming pool",
                "Angry avocado wielding a sword",
                "Pancake stack wearing a butter crown",
                "Erupting ice cream sundae volcano",
                "High-speed bullet sushi train",
                "Slice of pizza doing a kickflip",
                "Croissant shaped like a crescent moon",
                "Matcha latte art coming to life",
                "Taco truck parked on a mountaintop",
                "Giant donut acting as a ferris wheel",
                "Espresso machine powered by lightning",
                "Dumpling family relaxing in a steamer",
                "Waffle house made of real waffles",
                "Watermelon slice sailing as a boat",
                "Spaghetti tornado over a tiny village",
                "French fry castle guarded by ketchup"
            }
        ),
        ["Architecture"] = (
            "Dream homes, impossible buildings, and scenic places",
            new[]
            {
                "Cozy treehouse glowing with fairy lights",
                "Stormy lighthouse on a rocky cliff",
                "Underwater glass dome bedroom",
                "Tiny café built inside a giant teapot",
                "Futuristic neon skyscraper skyline",
                "Cozy igloo with a warm fireplace inside",
                "Floating torii gate at sunset",
                "Secret library hidden behind a waterfall",
                "Minimalist concrete house on a desert dune",
                "Train bridge crossing a foggy canyon",
                "Glass greenhouse suspended from a cliff",
                "Bookstore stacked ten stories tall",
                "Windmill bakery overlooking lavender fields",
                "Subterranean courtyard lit by skylights",
                "Rooftop garden above a rainy city",
                "Spiral staircase climbing into the clouds",
                "Floating cabin anchored on a quiet lake",
                "Observatory dome under the aurora borealis"
            }
        ),
        ["Memes & Chaos"] = (
            "Absurd scenes, dry humor, and internet energy",
            new[]
            {
                "Duck demanding grapes at a lemonade stand",
                "Dramatic squirrel holding a championship trophy",
                "Stickman battling a giant mouse cursor",
                "Pigeon wearing designer sunglasses",
                "Banana slipping on a human",
                "Skeleton chugging a gallon of milk",
                "Hamster driving a monster truck",
                "Cat knocking Earth off a table",
                "Frog sitting politely at a board meeting",
                "Toaster launching toast into orbit",
                "Traffic cone wearing a royal crown",
                "Cactus trying to hug a balloon",
                "Wi-Fi router meditating for better signal",
                "Chair sitting on a tiny human",
                "Seagull stealing an entire laptop",
                "Alarm clock running away on legs",
                "Cloud raining exclusively on one umbrella",
                "Coffee mug holding a tiny coffee mug"
            }
        )
    };

    public static async Task InitializeAsync(ArtAttackDbContext db)
    {
        const string schemaSql = """
            CREATE TABLE IF NOT EXISTS art_users (
                id uuid PRIMARY KEY,
                username varchar(32) NOT NULL UNIQUE,
                password_hash text NOT NULL,
                credits integer NOT NULL DEFAULT 0,
                total_wins integer NOT NULL DEFAULT 0,
                total_votes_cast integer NOT NULL DEFAULT 0,
                total_matches_drawn integer NOT NULL DEFAULT 0,
                created_at_utc timestamptz NOT NULL DEFAULT now()
            );

            CREATE TABLE IF NOT EXISTS art_categories (
                id integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                name varchar(64) NOT NULL UNIQUE,
                description varchar(200) NOT NULL DEFAULT '',
                icon varchar(16) NOT NULL DEFAULT '',
                accent_color varchar(16) NOT NULL DEFAULT '#0A0A0A'
            );

            CREATE TABLE IF NOT EXISTS art_themes (
                id integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
                category_id integer NOT NULL REFERENCES art_categories(id) ON DELETE CASCADE,
                prompt varchar(160) NOT NULL
            );

            CREATE TABLE IF NOT EXISTS art_matches (
                id uuid PRIMARY KEY,
                room_code varchar(16) NOT NULL DEFAULT '',
                room_name varchar(80) NOT NULL DEFAULT '',
                category_id integer NOT NULL REFERENCES art_categories(id) ON DELETE RESTRICT,
                theme_prompt varchar(160) NOT NULL DEFAULT '',
                winner_user_id uuid NULL REFERENCES art_users(id) ON DELETE SET NULL,
                winner_votes integer NOT NULL DEFAULT 0,
                total_drawers integer NOT NULL DEFAULT 0,
                total_voters integer NOT NULL DEFAULT 0,
                completed_at_utc timestamptz NOT NULL DEFAULT now()
            );

            CREATE TABLE IF NOT EXISTS art_match_submissions (
                id uuid PRIMARY KEY,
                match_id uuid NOT NULL REFERENCES art_matches(id) ON DELETE CASCADE,
                user_id uuid NOT NULL REFERENCES art_users(id) ON DELETE CASCADE,
                votes_received integer NOT NULL DEFAULT 0,
                rank integer NOT NULL DEFAULT 0,
                points_earned integer NOT NULL DEFAULT 0,
                strokes_json text NOT NULL DEFAULT '[]'
            );

            CREATE TABLE IF NOT EXISTS art_category_leaderboards (
                id uuid PRIMARY KEY,
                category_id integer NOT NULL REFERENCES art_categories(id) ON DELETE CASCADE,
                user_id uuid NOT NULL REFERENCES art_users(id) ON DELETE CASCADE,
                points integer NOT NULL DEFAULT 0,
                wins integer NOT NULL DEFAULT 0,
                matches_played integer NOT NULL DEFAULT 0,
                updated_at_utc timestamptz NOT NULL DEFAULT now(),
                CONSTRAINT uq_art_category_leaderboards_cat_user UNIQUE (category_id, user_id)
            );

            CREATE TABLE IF NOT EXISTS art_gallery_artworks (
                id uuid PRIMARY KEY,
                author_id uuid NOT NULL REFERENCES art_users(id) ON DELETE CASCADE,
                category_id integer NOT NULL REFERENCES art_categories(id) ON DELETE RESTRICT,
                theme_prompt varchar(160) NOT NULL,
                title varchar(80) NOT NULL,
                caption varchar(240) NOT NULL DEFAULT '',
                background_hex varchar(16) NOT NULL DEFAULT '#FFFFFF',
                strokes_json text NOT NULL DEFAULT '[]',
                created_at_utc timestamptz NOT NULL DEFAULT now()
            );

            CREATE TABLE IF NOT EXISTS art_gallery_votes (
                id uuid PRIMARY KEY,
                artwork_id uuid NOT NULL REFERENCES art_gallery_artworks(id) ON DELETE CASCADE,
                voter_id uuid NOT NULL REFERENCES art_users(id) ON DELETE CASCADE,
                created_at_utc timestamptz NOT NULL DEFAULT now(),
                CONSTRAINT uq_art_gallery_votes_artwork_voter UNIQUE (artwork_id, voter_id)
            );

            -- Enable Row Level Security (RLS) on all application tables for Supabase security compliance.
            -- Direct PostgREST anon access is restricted to public read-only catalog/gallery/leaderboard data;
            -- art_users remains completely locked down from public anon reads (writes go through the authenticated ASP.NET Core backend).
            ALTER TABLE art_users ENABLE ROW LEVEL SECURITY;
            ALTER TABLE art_categories ENABLE ROW LEVEL SECURITY;
            ALTER TABLE art_themes ENABLE ROW LEVEL SECURITY;
            ALTER TABLE art_matches ENABLE ROW LEVEL SECURITY;
            ALTER TABLE art_match_submissions ENABLE ROW LEVEL SECURITY;
            ALTER TABLE art_category_leaderboards ENABLE ROW LEVEL SECURITY;
            ALTER TABLE art_gallery_artworks ENABLE ROW LEVEL SECURITY;
            ALTER TABLE art_gallery_votes ENABLE ROW LEVEL SECURITY;

            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_policies WHERE tablename = 'art_categories' AND policyname = 'Public read categories') THEN
                    CREATE POLICY "Public read categories" ON art_categories FOR SELECT USING (true);
                END IF;
                IF NOT EXISTS (SELECT 1 FROM pg_policies WHERE tablename = 'art_themes' AND policyname = 'Public read themes') THEN
                    CREATE POLICY "Public read themes" ON art_themes FOR SELECT USING (true);
                END IF;
                IF NOT EXISTS (SELECT 1 FROM pg_policies WHERE tablename = 'art_matches' AND policyname = 'Public read matches') THEN
                    CREATE POLICY "Public read matches" ON art_matches FOR SELECT USING (true);
                END IF;
                IF NOT EXISTS (SELECT 1 FROM pg_policies WHERE tablename = 'art_category_leaderboards' AND policyname = 'Public read leaderboards') THEN
                    CREATE POLICY "Public read leaderboards" ON art_category_leaderboards FOR SELECT USING (true);
                END IF;
                IF NOT EXISTS (SELECT 1 FROM pg_policies WHERE tablename = 'art_gallery_artworks' AND policyname = 'Public read gallery') THEN
                    CREATE POLICY "Public read gallery" ON art_gallery_artworks FOR SELECT USING (true);
                END IF;
                IF NOT EXISTS (SELECT 1 FROM pg_policies WHERE tablename = 'art_gallery_votes' AND policyname = 'Public read gallery votes') THEN
                    CREATE POLICY "Public read gallery votes" ON art_gallery_votes FOR SELECT USING (true);
                END IF;
            END $$;
            """;

        await db.Database.ExecuteSqlRawAsync(schemaSql);

        // Upsert categories and ensure all 108 prompts exist
        var existingCategories = await db.Categories.Include(c => c.Themes).ToListAsync();
        foreach (var (name, (desc, prompts)) in SeedCatalog)
        {
            var cat = existingCategories.FirstOrDefault(c => c.Name == name);
            if (cat is null)
            {
                cat = new Category
                {
                    Name = name,
                    Description = desc,
                    Icon = "",
                    AccentColor = "#0A0A0A"
                };
                db.Categories.Add(cat);
                existingCategories.Add(cat);
            }

            var existingPrompts = cat.Themes.Select(t => t.Prompt).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var prompt in prompts)
            {
                if (!existingPrompts.Contains(prompt))
                {
                    cat.Themes.Add(new ThemePrompt { Prompt = prompt });
                }
            }
        }

        await db.SaveChangesAsync();
    }
}
