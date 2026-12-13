using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Creates DOTS building entities at runtime.
    /// Called by BuildingPlacementController after the player confirms a grid cell.
    /// Checks GridOccupancy before placing — returns false if the cell is taken.
    /// </summary>
    public class BuildingPlacer : MonoBehaviour
    {
        private EntityManager _em;

        void Start()
        {
            _em = World.DefaultGameObjectInjectionWorld.EntityManager;
        }

        /// <summary>
        /// Places a building entity at (gridX, gridY).
        /// Returns true on success, false if the cell is already occupied.
        /// Pass outputDirection for field-collector buildings; omit (null) for all others.
        /// </summary>
        /// <summary>
        /// True when a stream segment (Chemistry channel) lies beside the footprint of
        /// <paramref name="building"/> placed at (x, y). Used for the "No water" placement warning.
        /// </summary>
        public bool TouchesStream(int gridX, int gridY, BuildingSO building, int rotation, bool flipped)
        {
            if (building == null) return false;
            var baseFp = new UnityEngine.Vector2Int(Mathf.Max(1, building.footprint.x), Mathf.Max(1, building.footprint.y));
            var fp = PortUtils.RotatedFootprint(baseFp, rotation);
            using var q = _em.CreateEntityQuery(ComponentType.ReadOnly<StreamSegment>(), ComponentType.ReadOnly<ConveyorSegmentData>());
            var segs = q.ToComponentDataArray<ConveyorSegmentData>(Unity.Collections.Allocator.Temp);
            bool touches = false;
            foreach (var s in segs)
            {
                int dx = s.Cell.x < gridX ? gridX - s.Cell.x : s.Cell.x - (gridX + fp.x - 1);
                int dy = s.Cell.y < gridY ? gridY - s.Cell.y : s.Cell.y - (gridY + fp.y - 1);
                if (dx < 0) dx = 0;
                if (dy < 0) dy = 0;
                if (dx + dy == 1) { touches = true; break; }
            }
            segs.Dispose();
            return touches;
        }

        public bool PlaceBuilding(int gridX, int gridY, BuildingSO building, RecipeSO recipe,
                                  int? outputDirection = null, int rotation = 0, bool flipped = false,
                                  int speedLevel = 1, int storageLevel = 1, int inputLevel = 1,
                                  int[] portFilters = null, int stackSize = 1, int[] storageTargets = null,
                                  bool keepOutput = false, bool inputOff = false,
                                  int stackHeight = 1, int stackLevel = 1, float buildWork = 0f, float crewWear = 0f)
        {
            int fw = 1, fh = 1;
            var baseFootprint = new UnityEngine.Vector2Int(1, 1);
            if (building != null)
            {
                baseFootprint = new UnityEngine.Vector2Int(
                    Mathf.Max(1, building.footprint.x),
                    Mathf.Max(1, building.footprint.y));
                var rotatedFp = PortUtils.RotatedFootprint(baseFootprint, rotation);
                fw = rotatedFp.x;
                fh = rotatedFp.y;
            }

            if (GridOccupancy.Instance != null && !GridOccupancy.Instance.TryOccupyRect(gridX, gridY, fw, fh))
            {
                GameLogger.Develop($"[BuildingPlacer] Cells ({gridX},{gridY}) + {fw}x{fh} footprint are occupied.");
                return false;
            }

            Crew.CrewNavHost.SetFootprint(gridX, gridY, fw, fh, true);   // workers walk around it (C4a)

            bool hasPorts = building?.ports != null && building.ports.Length > 0;

            var archetype = _em.CreateArchetype(
                typeof(BuildingData),
                typeof(GridPosition),
                typeof(RecipeProcessData),
                typeof(RecipeInputSlot),
                typeof(RecipeOutputSlot),
                typeof(PlacedPortData),
                typeof(BuildingOutputSlot),
                typeof(BuildingInputSlot),
                typeof(CraftStagingSlot),       // creation buffer for the current craft (CraftStaging)
                typeof(BuildingInventoryConfig),
                typeof(CraftedOutputEvent)   // drained each frame by ProductionAchievementBridge
            );

            var entity = _em.CreateEntity(archetype);

            _em.SetComponentData(entity, new BuildingData
            {
                BuildingType        = building != null ? building.buildingId : 0,
                UpgradeLevel        = speedLevel,
                StorageUpgradeLevel = storageLevel,
                InputUpgradeLevel   = inputLevel,
                ProductionSpeed     = BuildingSO.ProductionSpeedForLevel(building, speedLevel),
                IsActive            = true
            });

            _em.AddComponentData(entity, new BuildingTransformData
            {
                Rotation = rotation,
                Flipped  = flipped
            });

            _em.SetComponentData(entity, new GridPosition
            {
                Cell = new int2(gridX, gridY)
            });

            int   recipeId  = recipe != null ? recipe.recipeId      : -1;
            // A stackable building (Physics lattice L3) keeps its layers and efficiency level on one entity.
            if (StackRules.IsStackable(building))
                _em.AddComponentData(entity, new BuildingStack
                {
                    Height = Mathf.Clamp(stackHeight, 1, building.stackCap),
                    Level  = Mathf.Clamp(stackLevel, 1, StackRules.MaxEfficiencyLevel(building))
                });
            float craftTime = recipe != null ? StackRules.CraftTime(recipe, building, stackLevel) : 1f;

            _em.SetComponentData(entity, new RecipeProcessData
            {
                RecipeID        = recipeId,
                CraftTime       = craftTime,
                Progress        = 0f,
                InputsSatisfied = false,
                ByproductEntropy = recipe != null ? recipe.EscapeEntropyPerCraft : 0f,
                LoopEntropy      = recipe != null ? recipe.loopEntropy : 0f
            });

            _em.SetComponentData(entity, new BuildingInventoryConfig
            {
                OutputCapacity = BuildingSO.OutputCapacityForLevel(building, storageLevel),
                InputCapacity  = BuildingSO.InputCapacityForLevel(building, inputLevel)
            });

            if (recipe != null)
            {
                var inputBuf = _em.GetBuffer<RecipeInputSlot>(entity);
                foreach (var input in recipe.inputs)
                {
                    if (input.item == null) continue;
                    inputBuf.Add(new RecipeInputSlot
                    {
                        ItemID   = input.item.itemId,
                        Quantity = input.quantity
                    });
                }

                var outputBuf = _em.GetBuffer<RecipeOutputSlot>(entity);
                if (recipe.atpPerMinute <= 0f)   // an ATP Spring gives ATP, no items
                foreach (var (item, qty) in recipe.ProducedOutputs())
                    outputBuf.Add(new RecipeOutputSlot { ItemID = item.itemId, Quantity = qty });
            }

            if (outputDirection.HasValue)
            {
                _em.AddComponentData(entity, new OutputDirectionData { Direction = outputDirection.Value });

                // Legacy field-collector: no port layout defined in BuildingSO, so add the output
                // port manually from the chosen output direction.
                var portBuf = _em.GetBuffer<PlacedPortData>(entity);
                portBuf.Add(new PlacedPortData
                {
                    PortType = (int)PortType.Output,
                    CellX    = gridX,
                    CellY    = gridY,
                    Facing   = outputDirection.Value
                });
            }

            if (building?.isEntropySink == true)
            {
                _em.AddComponentData(entity, new EntropySinkTag());
                _em.AddComponentData(entity, new SinkActivity());   // burn counter the sink's structure reads
            }
            if (building != null && building.IsFixedSink)
                _em.AddComponentData(entity, new DemonTag());

            // Bespoke procedural structure selector (data-driven, no hardcoded ids). Collectors and
            // entropy sinks are detected by their gameplay components; everything else that declares a
            // structureKind gets it here so BuildingVisualizer can pick the right form on place + load.
            if (building != null && building.structureKind != BuildingStructureKind.None)
                _em.AddComponentData(entity, new BuildingVisualStyle { Kind = (int)building.structureKind });

            // Any MustBeOnField building (port-layout or legacy) is an autonomous collector.
            // CollectorData must be added AFTER the entity archetype is fixed by AddComponentData
            // calls above, and regardless of whether the building defines a port layout.
            if (building?.placementRule == PlacementRule.MustBeOnField)
            {
                // At the building's speed level: a load restores upgraded harvesters at their real rate.
                float rate = BuildingSO.CollectorRateForLevel(building, speedLevel, recipe);
                _em.AddComponentData(entity, new CollectorData { OutputRate = rate, Timer = 0f });
                if (recipe != null && recipe.atpPerMinute > 0f)
                    _em.AddComponentData(entity, new AtpSource
                    {
                        PerRate = recipe.atpPerMinute / BuildingSO.CollectorRateForLevel(building, 1, recipe)
                    });
            }

            if (fw > 1 || fh > 1)
                _em.AddComponentData(entity, new BuildingFootprint { Width = fw, Height = fh });

            // Power: generators emit eV + a coverage radius; consumers carry their draw and a status
            // slot that PowerGridSystem writes each frame. All values scale with the speed level.
            if (building != null && building.isPowerSource)
            {
                float outputEV = BuildingSO.PowerOutputForLevel(building, speedLevel);
                _em.AddComponentData(entity, new PowerNodeData
                {
                    MaxEV           = outputEV,
                    CurrentEV       = outputEV,
                    InfluenceRadius = BuildingSO.InfluenceRadiusForLevel(building, speedLevel),
                    LinkRadius      = BuildingSO.LinkRadiusForLevel(building, speedLevel),
                    IsGridLinked    = false
                });
            }
            else if (building != null && building.requiresPower)
            {
                _em.AddComponentData(entity, new PowerConsumer
                {
                    DrawEV = StackRules.DrawEV(building, speedLevel, recipe, stackLevel)
                });
                _em.AddComponentData(entity, new PowerStatus { IsConnected = 0, ThrottleRatio = 0f });
            }

            // Streams (stream worlds): a Spring heads a stream; a building with a flow draw takes its
            // share from the stream beside it and StreamFlowSystem writes how much it got.
            if (building != null && building.isSpring)
                _em.AddComponentData(entity, new StreamSource { Flow = building.streamFlow });
            if (building != null && building.flowDraw > 0f)
            {
                _em.AddComponentData(entity, new StreamConsumer { Draw = building.flowDraw });
                _em.AddComponentData(entity, new StreamStatus { OnStream = 0, Ratio = 0f });
                // A harvester's products ride the stream in stacks of this many (1-5) once stacking is researched (#829).
                // Crafters drop one at a time, so they get no setting (an older save's crafter setting is dropped).
                if (StreamStackRules.HasStackSetting(building))
                    _em.AddComponentData(entity, new StreamStack { Size = (byte)StreamStackRules.Clamp(stackSize) });
            }

            // Living worlds: no belts, so everything feeds by reach (FeedingSystem).
            if (building != null && !building.isEntropySink && WorldRules.IsLivingWorld(_em))
                _em.AddComponentData(entity, new LivingBuilding
                {
                    Reach = building.reachTiles, BaseReach = building.reachTiles, Keep = (byte)(keepOutput ? 1 : 0), AtpPerCraft = building.atpPerCraft
                });

            if (inputOff) _em.AddComponentData(entity, new InputOff());

            // Crew world (C6b): a building the player places stands as a construction site until builders have put it up. buildWork 0 (every other
            // world, base buildings, a load of an old save or a built one) places it built.
            if (CrewBuild.IsSite(buildWork))
                _em.AddComponentData(entity, new UnderConstruction { WorkLeft = buildWork, Total = CrewBuild.TotalFor(CrewConfig.Current, buildWork) });

            // Crew world (C6c): a worn building is placed at the condition it was saved with. A new or as-new one gets its CrewCondition from CrewService.
            if (crewWear > 0f && !CrewBuild.IsSite(buildWork))
                _em.AddComponentData(entity, new CrewCondition { Value = Mathf.Clamp(CrewWear.Full - crewWear, 0f, CrewWear.Full) });

            if (hasPorts)
            {
                var portBuf = _em.GetBuffer<PlacedPortData>(entity);
                foreach (var port in building.ports)
                {
                    var (relCell, dir) = PortUtils.TransformPort(port, baseFootprint, flipped, rotation);
                    portBuf.Add(new PlacedPortData
                    {
                        PortType = (int)port.portType,
                        CellX    = gridX + relCell.x,
                        CellY    = gridY + relCell.y,
                        Facing   = (int)dir
                    });
                }
            }

            if (building != null && (building.isItemFilter || building.assignableOutputs))
                AddFilterComponents(entity, portFilters, building.isItemFilter);
            if (building != null && building.isStorage)
                AddStorageComponents(entity, storageTargets);

            GameLogger.Develop($"[BuildingPlacer] Placed '{building?.displayName ?? "Building"}' at ({gridX},{gridY}) footprint {fw}x{fh} rotation={rotation} flipped={flipped}");
            return true;
        }

        /// <summary>
        /// Moves the placed building <paramref name="e"/> to (gridX, gridY) with a new rotation and flip,
        /// keeping its entity (and so its items, progress, recipe, upgrades). Swaps its grid
        /// occupancy from the old footprint to the new one; returns false, changing nothing, if the new
        /// footprint is taken by anything else. The caller redraws the building and belts.
        /// </summary>
        public bool MoveBuilding(Entity e, BuildingSO building, int gridX, int gridY,
                                 int rotation, bool flipped, int? outputDirection)
        {
            if (!_em.Exists(e) || !_em.HasComponent<GridPosition>(e)) return false;

            var old = _em.GetComponentData<GridPosition>(e).Cell;
            int ow = 1, oh = 1;
            if (_em.HasComponent<BuildingFootprint>(e))
            {
                var ofp = _em.GetComponentData<BuildingFootprint>(e);
                ow = ofp.Width;
                oh = ofp.Height;
            }

            var baseFp = building == null
                ? new UnityEngine.Vector2Int(1, 1)
                : new UnityEngine.Vector2Int(Mathf.Max(1, building.footprint.x), Mathf.Max(1, building.footprint.y));
            var fp = PortUtils.RotatedFootprint(baseFp, rotation);

            var occupancy = GridOccupancy.Instance;
            if (occupancy != null)
            {
                occupancy.ReleaseRect(old.x, old.y, ow, oh);
                if (!occupancy.TryOccupyRect(gridX, gridY, fp.x, fp.y))
                {
                    occupancy.RegisterRect(old.x, old.y, ow, oh);
                    GameLogger.Develop($"[BuildingPlacer] Move to ({gridX},{gridY}) {fp.x}x{fp.y} blocked; building stays at ({old.x},{old.y}).");
                    return false;
                }
            }

            BuildingMove.Apply(_em, e, building, gridX, gridY, rotation, flipped, outputDirection);
            Crew.CrewNavHost.SetFootprint(old.x, old.y, ow, oh, false);   // workers walk around it (C4a): free the old cells first
            Crew.CrewNavHost.SetFootprint(gridX, gridY, fp.x, fp.y, true);
            CrewService.Instance?.OnBuildingMoved(old.x, old.y, gridX, gridY);   // its hauling priority follows it (C4c)
            GameLogger.Develop($"[BuildingPlacer] Moved '{building?.displayName ?? "Building"}' ({old.x},{old.y}) -> ({gridX},{gridY}) rotation={rotation} flipped={flipped}");
            return true;
        }

        /// <summary>Storage (chem cycles): its loop list (saved, or empty) and the buffers StorageSystem uses.</summary>
        private void AddStorageComponents(Entity entity, int[] storageTargets)
        {
            _em.AddComponent<StorageTag>(entity);
            _em.AddComponentData(entity, new StorageStatus());
            _em.AddBuffer<StorageLoopRecipe>(entity);
            _em.AddBuffer<StorageOverflowSlot>(entity);
            _em.AddBuffer<StorageLoopCount>(entity);
            _em.AddBuffer<FilterSeenItem>(entity);   // what has arrived, offered as rows in the inspector
            StorageSystem.WriteTargets(_em.AddBuffer<StorageTarget>(entity), StorageRules.Parse(storageTargets));
        }

        /// <summary>
        /// Filter (#321) or a building with assignable outputs (#322): its routing rules, one box per output side
        /// (2026-12-08). Saved rules are kept; any output side without one gets an empty box (everything else),
        /// so a new building sends anything out of every side that has a belt.
        /// </summary>
        private void AddFilterComponents(Entity entity, int[] portFilters, bool isFilter)
        {
            var rules = PortFilterRules.Parse(portFilters);
            var ports = _em.GetBuffer<PlacedPortData>(entity, isReadOnly: true);
            var outFacings = new List<int>(4);
            for (int i = 0; i < ports.Length; i++)
                if (ports[i].PortType == (int)PortType.Output && !outFacings.Contains(ports[i].Facing))
                    outFacings.Add(ports[i].Facing);
            PortFilterRules.FillEmptySides(rules, outFacings);

            // A Filter also moves items through itself and lists what it has seen; a building with assignable
            // outputs (the Decay Chamber, #322) only uses the per-side rules for its own products.
            if (isFilter)
            {
                _em.AddComponent<ItemFilterTag>(entity);
                _em.AddBuffer<FilterSeenItem>(entity);
            }
            FilterSystem.WriteRules(_em.AddBuffer<OutputPortFilter>(entity), rules);
        }
    }
}
