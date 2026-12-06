namespace MabiLifeAssistant.Tests;

public sealed class PortalModuleTests
{
    [Fact]
    public void Catalog_exposes_life_assistant_as_the_only_available_automation_module()
    {
        var automationModules = MabiLifeAssistant.PortalModuleCatalog.All
            .Where(module => module.IsAutomation)
            .ToArray();

        var life = Assert.Single(automationModules);
        Assert.Equal("life", life.Id);
        Assert.True(life.IsAvailable);
    }

    [Fact]
    public void Removed_character_module_is_not_listed_and_falls_back_to_home()
    {
        Assert.DoesNotContain(PortalModuleCatalog.All, module => module.Id == "character");
        Assert.Equal("home", PortalModuleCatalog.Get("character").Id);
    }

    [Fact]
    public void Removed_combat_module_is_not_listed_and_falls_back_to_home()
    {
        Assert.DoesNotContain(MabiLifeAssistant.PortalModuleCatalog.All, module => module.Id == "combat");
        Assert.Equal("home", MabiLifeAssistant.PortalModuleCatalog.Get("combat").Id);
    }

    [Fact]
    public void Profession_guides_are_available_and_are_not_an_automation_module()
    {
        var guides = MabiLifeAssistant.PortalModuleCatalog.Get("guides");

        Assert.Equal("職業攻略", guides.Title);
        Assert.True(guides.IsAvailable);
        Assert.False(guides.IsAutomation);
    }

    [Fact]
    public void Unknown_module_ids_fall_back_to_home()
    {
        var module = MabiLifeAssistant.PortalModuleCatalog.Get("not-a-module");

        Assert.Equal("home", module.Id);
        Assert.True(module.IsAvailable);
    }
}
