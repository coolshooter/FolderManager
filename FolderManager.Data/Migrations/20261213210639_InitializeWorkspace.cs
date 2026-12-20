using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FolderManager.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitializeWorkspace : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // EF has no conditional create operation. Keep the legacy v1/v2 tables in place and let
            // EF record the baseline in its own migration history in the same transaction.
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS item (
                    id TEXT NOT NULL CONSTRAINT PK_item PRIMARY KEY,
                    kind INTEGER NOT NULL, name TEXT NOT NULL,
                    path TEXT COLLATE NOCASE, parent TEXT COLLATE NOCASE,
                    target TEXT CONSTRAINT FK_item_item_target REFERENCES item(id) ON DELETE CASCADE,
                    pin INTEGER NOT NULL DEFAULT 0, automatic INTEGER NOT NULL DEFAULT 0,
                    modified INTEGER, missing INTEGER, fingerprint TEXT
                );
                CREATE TABLE IF NOT EXISTS relation (
                    a TEXT NOT NULL CONSTRAINT FK_relation_item_a REFERENCES item(id) ON DELETE CASCADE,
                    b TEXT NOT NULL CONSTRAINT FK_relation_item_b REFERENCES item(id) ON DELETE CASCADE,
                    CONSTRAINT PK_relation PRIMARY KEY(a,b), CONSTRAINT relation_order CHECK(a < b)
                );
                CREATE TABLE IF NOT EXISTS usage (
                    id TEXT NOT NULL CONSTRAINT FK_usage_item_id REFERENCES item(id) ON DELETE CASCADE,
                    day INTEGER NOT NULL, weight REAL NOT NULL, CONSTRAINT PK_usage PRIMARY KEY(id,day)
                );
                CREATE TABLE IF NOT EXISTS workspace_state (
                    key TEXT NOT NULL CONSTRAINT PK_workspace_state PRIMARY KEY, value INTEGER NOT NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS item_path ON item(path);
                CREATE INDEX IF NOT EXISTS item_parent ON item(parent);
                CREATE INDEX IF NOT EXISTS item_target ON item(target);
                CREATE INDEX IF NOT EXISTS item_missing ON item(missing) WHERE missing IS NOT NULL;
                CREATE UNIQUE INDEX IF NOT EXISTS auto_link ON item(parent,target) WHERE automatic = 1;
                CREATE INDEX IF NOT EXISTS relation_b ON relation(b);
                PRAGMA user_version=2;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "relation");

            migrationBuilder.DropTable(
                name: "usage");

            migrationBuilder.DropTable(
                name: "workspace_state");

            migrationBuilder.DropTable(
                name: "item");

            migrationBuilder.Sql("PRAGMA user_version=0;");
        }
    }
}
