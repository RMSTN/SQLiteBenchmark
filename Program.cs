using System.Drawing;
using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Data.Sqlite;
using SQLitePCL;
using System.Text;
using System.Collections.Generic;

namespace SQLiteBenchmark
{
    class Program
    {
        static void Main(string[] args)
        {
            StringBuilder rapport = new StringBuilder();
            long tempsEcriture = 0;
            long tempsLecture = 0;
            long tempsRecherche = 0;
            
            bool chiffre = args.Length > 0 &&
                           args[0].ToLower() == "cipher";

            int nombrePersonnes = 2000;
            int tailleImage = 200_000;

            string chemin = chiffre
                ? "test_cipher.db"
                : "test_plain.db";

            // Initialisation de SQLite3 Multiple Ciphers
            Batteries_V2.Init();

            // Suppression des anciennes bases
            foreach (var f in new[] {
                chemin,
                chemin + "-wal",
                chemin + "-shm"
            })
            {
                if (File.Exists(f))
                    File.Delete(f);
            }

            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = chemin
            };

            //if (chiffre)
            //    builder.Password = "MotDePasseDeTest123";

            string connectionString = builder.ToString();

            Console.WriteLine("--------------------------------");
            Console.WriteLine("SQLite Benchmark");
            Console.WriteLine("--------------------------------");

            Console.WriteLine("Mode : " +
                (chiffre ? "Chiffre" : "Non chiffre"));

            Console.WriteLine("Personnes : " + nombrePersonnes);
            Console.WriteLine("Taille photo : " +
                (tailleImage / 1000) + " Ko");

            using (var con = new SqliteConnection(connectionString))
            {
                con.Open();

              // Activation du chiffrement SQLCipher.
if (chiffre)
{
    using (var keyCmd = con.CreateCommand())
    {
        keyCmd.CommandText = @"
            PRAGMA cipher = 'sqlcipher';
            PRAGMA legacy = 4;
            PRAGMA key = 'MotDePasseDeTest123';
        ";

        keyCmd.ExecuteNonQuery();
    }
}


                // Vérification du moteur
                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = "SELECT sqlite3mc_version()";
                    Console.WriteLine("Moteur : " +
                        cmd.ExecuteScalar());
                }

                // Création des tables
                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = @"
                    CREATE TABLE personnes (
                        id INTEGER PRIMARY KEY,
                        nom TEXT NOT NULL,
                        prenom TEXT NOT NULL,
                        Poste_fonction TEXT
                    );

                    CREATE TABLE photos (
                        personne_id INTEGER PRIMARY KEY
                            REFERENCES personnes(id),
                        image BLOB NOT NULL
                    );";

                    cmd.ExecuteNonQuery();
                }

                // ---------- ECRITURE ----------
                var random = new Random(42);
                var sw = Stopwatch.StartNew();

                using (var transaction = con.BeginTransaction())
                {
                    using (var cmdPersonne = con.CreateCommand())
                    using (var cmdPhoto = con.CreateCommand())
                    {
                        cmdPersonne.Transaction = transaction;
                        cmdPhoto.Transaction = transaction;

                        cmdPersonne.CommandText =
                            @"INSERT INTO personnes
                            (id, nom, prenom, Poste_fonction)
                            VALUES ($id, $nom, $prenom, $poste)";

                        var pId = cmdPersonne.Parameters.Add(
                            "$id", SqliteType.Integer);
                        var pNom = cmdPersonne.Parameters.Add(
                            "$nom", SqliteType.Text);
                        var pPrenom = cmdPersonne.Parameters.Add(
                            "$prenom", SqliteType.Text);
                        var pPoste = cmdPersonne.Parameters.Add(
                            "$poste", SqliteType.Text);

                        cmdPhoto.CommandText =
                            @"INSERT INTO photos
                            (personne_id, image)
                            VALUES ($id, $image)";

                        var phId = cmdPhoto.Parameters.Add(
                            "$id", SqliteType.Integer);
                        var phImage = cmdPhoto.Parameters.Add(
                            "$image", SqliteType.Blob);

                        for (int i = 1; i <= nombrePersonnes; i++)
                        {
                            pId.Value = i;
                            pNom.Value = "Nom" + i;
                            pPrenom.Value = "Prenom" + i;
                            pPoste.Value =
                                "Description de poste de test.";

                            cmdPersonne.ExecuteNonQuery();

                            byte[] image = new byte[tailleImage];
                            random.NextBytes(image);

                            phId.Value = i;
                            phImage.Value = image;

                            cmdPhoto.ExecuteNonQuery();
                        }
                    }

                    transaction.Commit();
                }

                sw.Stop();

                Console.WriteLine(
                    "Ecriture : " + sw.ElapsedMilliseconds + " ms");

               tempsEcriture = sw.ElapsedMilliseconds;
                
                // ---------- LECTURE ----------
                sw.Restart();

                long octetsLus = 0;

                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = "SELECT image FROM photos";

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            byte[] data = (byte[])reader["image"];
                            octetsLus += data.Length;
                        }
                    }
                }

                sw.Stop();

                Console.WriteLine(
                    "Lecture : " + sw.ElapsedMilliseconds +
                    " ms (" + (octetsLus / 1000000) + " Mo)");

                tempsLecture = sw.ElapsedMilliseconds;
                
                // ---------- RECHERCHE ----------
                sw.Restart();

                int trouvees;

                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText =
                        "SELECT COUNT(*) FROM personnes " +
                        "WHERE nom LIKE 'Nom1%'";

                    trouvees = Convert.ToInt32(
                        cmd.ExecuteScalar());
                }

                sw.Stop();

                Console.WriteLine(
                    "Recherche : " + trouvees + " resultats, " +
                    sw.ElapsedMilliseconds + " ms");
                
                tempsRecherche = sw.ElapsedMilliseconds;
                
                Console.WriteLine("--------------------------------");
                Console.WriteLine("TEST TERMINE");
            }

            //fermeture de la con
// test sécurité de la base
if (chiffre)
{
    Console.WriteLine();
    Console.WriteLine("=== VERIFICATION DU CHIFFREMENT ===");

    // Test 1 : vérifier l'en-tête du fichier
    byte[] header = new byte[16];

    using (var fs = new FileStream(
    chemin,
    FileMode.Open,
    FileAccess.Read,
    FileShare.ReadWrite | FileShare.Delete))
{
    fs.Read(header, 0, header.Length);
}

    string signature = Encoding.ASCII.GetString(header);

    bool sqliteVisible = signature.StartsWith("SQLite format 3");

    Console.WriteLine(
        "Signature SQLite visible : " + sqliteVisible);

    // Test 2 : essayer un mauvais mot de passe
    bool mauvaisMotDePasseRefuse = false;

    try
    {
        using (var test = new SqliteConnection(
            "Data Source=" + chemin))
        {
            test.Open();

            using (var cmd = test.CreateCommand())
            {
                cmd.CommandText =
                    "PRAGMA cipher = 'sqlcipher'";
                cmd.ExecuteNonQuery();

                cmd.CommandText = "PRAGMA legacy = 4";
                cmd.ExecuteNonQuery();

                cmd.CommandText =
                    "PRAGMA key = 'MauvaisMotDePasse'";
                cmd.ExecuteNonQuery();

                // Cette lecture doit échouer
                cmd.CommandText =
                    "SELECT COUNT(*) FROM sqlite_master";

                cmd.ExecuteScalar();
            }
        }
    }
    catch (SqliteException)
    {
        mauvaisMotDePasseRefuse = true;
    }

    Console.WriteLine(
        "Mauvais mot de passe refuse : " +
        mauvaisMotDePasseRefuse);

    if (!sqliteVisible && mauvaisMotDePasseRefuse)
        Console.WriteLine("VERIFICATION REUSSIE");
    else
        Console.WriteLine("ATTENTION : VERIFICATION ECHOUEE") ;
}
//fin test sécurité 
            // ---------- GENERATION IMAGE EXEMPLE ----------
using (var con = new SqliteConnection(connectionString))
{
    con.Open();

    if (chiffre)
    {
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = @"
                PRAGMA cipher = 'sqlcipher';
                PRAGMA legacy = 4;
                PRAGMA key = 'MotDePasseDeTest123';
            ";
            cmd.ExecuteNonQuery();
        }
    }

    using (var cmd = con.CreateCommand())
    {
        cmd.CommandText =
            "SELECT image FROM photos WHERE personne_id = 1";

        byte[] donnees = (byte[])cmd.ExecuteScalar();

        CreerImageAleatoire("photo_exemple.png", donnees);

        Console.WriteLine("Image exemple créée : photo_exemple.png");
    }
}
            //fin création image
            
SqliteConnection.ClearAllPools();
            
            // ---------- SUPPRESSION DES BASES ----------
foreach (var f in new[]
{
    chemin,
    chemin + "-wal",
    chemin + "-shm"
})
{
    if (File.Exists(f))
        File.Delete(f);
}

Console.WriteLine("Base de données supprimée.");
            //fin nettoyage de la base 
                    Console.WriteLine("Base de données supprimée.");
        
            rapport.AppendLine("=== BENCHMARK SQLITE ===");
rapport.AppendLine("Mode : " + (args.Length > 0 ? args[0] : "normal"));
rapport.AppendLine("Personnes : " + nombrePersonnes);
rapport.AppendLine("Taille photo : " + (tailleImage / 1000) + " Ko");
rapport.AppendLine("Moteur : SQLite3 Multiple Ciphers 2.8.0");
rapport.AppendLine("Ecriture : " + tempsEcriture + " ms");
rapport.AppendLine("Lecture : " + tempsLecture + " ms");
rapport.AppendLine("Recherche : " + tempsRecherche + " ms");
rapport.AppendLine();
            File.AppendAllText(
           "rapport_benchmark.txt",
            rapport.ToString(),
            Encoding.UTF8
            );
        } // Fin Main

        // Création PNG à partir des données aléatoires
        static void CreerImageAleatoire(string cheminImage, byte[] donnees)
        {
            using (var bitmap = new Bitmap(200, 200))
            {
                for (int y = 0; y < 200; y++)
                {
                    for (int x = 0; x < 200; x++)
                    {
                        int index = (y * 200 + x) % donnees.Length;

                        int r = donnees[index];
                        int g = donnees[(index + 1) % donnees.Length];
                        int b = donnees[(index + 2) % donnees.Length];

                        bitmap.SetPixel(x, y, Color.FromArgb(r, g, b));
                    }
                }

                bitmap.Save(
                    cheminImage,
                    System.Drawing.Imaging.ImageFormat.Png);
            }
        } // Fin fonction PNG
    } // Fin classe Program
} // Fin namespace
