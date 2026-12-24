using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CitaMed.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MemberAvatar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AvatarFileKey",
                table: "Users",
                type: "varchar(40)",
                unicode: false,
                maxLength: 40,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AvatarFileKey",
                table: "Users");
        }
    }
}
