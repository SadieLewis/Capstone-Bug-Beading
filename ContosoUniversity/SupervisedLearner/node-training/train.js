//trains using labeled examples, gets input interactions and labels for interactions then makes observations based on them
const tf = require("@tensorflow/tfjs");
const fs = require("fs");
const path = require("path");

//Files and folders
const SYNTHETIC_DATA_PATH = path.join(
    __dirname,
    "synthetic-training-data.json"
);

const REAL_DATA_PATH = path.join(
    __dirname,
    "training-data.json"
);

const MODEL_DIRECTORY = path.join(
    __dirname,
    "models",
    "engagement-model"
);
console.log("Running train.js from:", __filename);
console.log("Model output directory:", MODEL_DIRECTORY);

//Features used by learner
const FEATURES = [
    "totalHovers",
    "titleHovers",
    "imageHovers",
    "totalClicks",
    "imageClicks",
    "totalHoverDuration",
    "averageHoverDuration",
    "uniquePages"
];

function getClassCounts(rows) {
    const high = rows.filter(example => example.highEngagement === true).length;
    return {high, low: rows.length - high};
}

function checkBothClasses(rows, name) {
    const counts = getClassCounts(rows);
    if (counts.high === 0 || counts.low === 0) {
        throw new Error(
            '${name} must contain both engagement classes.'
        );
    }
}

function calculateNormalization(rows) {
    const means = FEATURES.map(feature => {
        return rows.reduce((sum, example) => sum + example[feature], 0) / rows.length;
    });
    const standardDeviations = FEATURES.map(
        (feature, index) => {
            const variance = rows.reduce(
                (sum, example) => {
                    const difference = example[feature] - means[index];
                    return sum + difference * difference;
                },
                0
            ) / rows.length;
            const standardDeviation = Math.sqrt(variance);
            return standardDeviation === 0 ? 1 : standardDeviation;
        }
    );
    return {means, standardDeviations};
}

function createFeatureTensor(rows, normalization) {
    const values = rows.map(example => {
        return FEATURES.map((feature, index) => {
            return (
                example[feature] - normalization.means[index]
            ) / normalization.standardDeviations[index];
        });
    });
    return tf.tensor2d(values, [rows.length, FEATURES.length]);
}

function createLabelTensor(rows) {
    const labels = rows.map(example => [example.highEngagement ? 1 : 0]);
    return tf.tensor2d(labels, [rows.length, 1]);
}

async function main() {
    //Confirm the dataset exists first
    let DATA_PATH = SYNTHETIC_DATA_PATH;
    let datasetType = "synthetic";
    if (fs.existsSync(REAL_DATA_PATH)) {
        const realExamples = JSON.parse(
            fs.readFileSync(REAL_DATA_PATH, "utf8")
        );
        if (Array.isArray(realExamples) && realExamples.length >= 10) {
            DATA_PATH = REAL_DATA_PATH;
            datasetType = "real";
        }
    }
    if (!fs.existsSync(DATA_PATH)) {
        throw new Error("No suitable training dataset was found.");
    }
    const examples = JSON.parse(fs.readFileSync(DATA_PATH, "utf8"));
    console.log("Selected dataset:", datasetType);
    console.log("Dataset path:", DATA_PATH);

    //Split by observation period so products from the same period stay together
    const periods = [...new Set(examples.map(x => x.observationStartUtc))].sort();
    if (periods.length < 3) {
        throw new Error("Not enough distinct observation periods.");
    }

    const trainingEnd = Math.floor(periods.length * 0.70);
    const validationEnd = Math.floor(periods.length * 0.85);
    const trainingPeriods = new Set(periods.slice(0, trainingEnd));
    const validationPeriods = new Set(periods.slice(trainingEnd, validationEnd));
    const testPeriods = new Set(periods.slice(validationEnd));
    const trainingExamples = examples.filter(x => trainingPeriods.has(x.observationStartUtc));
    const validationExamples = examples.filter(x => validationPeriods.has(x.observationStartUtc));
    const testExamples = examples.filter(x => testPeriods.has(x.observationStartUtc));

    //Ensure all three groups contain both labels
    checkBothClasses(trainingExamples, "Training data");
    checkBothClasses(validationExamples, "Validation data");
    checkBothClasses(testExamples, "Test data");

    console.log("\nDataset loaded successfully.");
    console.log("Total examples:", examples.length);
    console.log("Training examples:", trainingExamples.length);
    console.log("Validation examples:", validationExamples.length);
    console.log("Test examples:", testExamples.length);

    console.log("Training labels:", getClassCounts(trainingExamples));
    //Normalization
    const normalization = calculateNormalization(trainingExamples);
    const trainXs = createFeatureTensor(trainingExamples, normalization);
    const trainYs = createLabelTensor(trainingExamples);
    const validationXs = createFeatureTensor(validationExamples, normalization);
    const validationYs = createLabelTensor(validationExamples);
    const testXs = createFeatureTensor(testExamples, normalization);
    const model = tf.sequential();

    model.add(tf.layers.dense({
        inputShape: [FEATURES.length],
        units: 16,
        activation: "relu"
    }));

    model.add(tf.layers.dense({
        units: 8,
        activation: "relu"
    }));

    model.add(tf.layers.dense({
        units: 1,
        activation: "sigmoid"
    }));

    //Configure model training
    model.compile({
        optimizer: tf.train.adam(0.001),
        loss: "binaryCrossentropy",
        metrics: ["accuracy"]
    });

    console.log("\nBeginning model training...");

    try {
        const history = await model.fit(
            trainXs,
            trainYs,
            {
                epochs: 60,
                batchSize: 16,
                shuffle: true,
                validationData: [validationXs, validationYs],
                verbose: 0
            }
        );
        const completedEpochs = history.epoch.length;
        const finalLoss = history.history.loss[completedEpochs - 1];
        console.log("\nTraining completed.");
        console.log("Epochs completed:", completedEpochs);
        console.log("Final training loss:", finalLoss.toFixed(4));
        //Test using data that was not used for training or validation
        const predictionTensor = model.predict(testXs);
        const probabilities = Array.from(await predictionTensor.data());
        const actualLabels = testExamples.map(x => x.highEngagement ? 1 : 0);
        let truePositive = 0;
        let trueNegative = 0;
        let falsePositive = 0;
        let falseNegative = 0;
        probabilities.forEach((probability, index) => {
            const predicted = probability >= 0.5 ? 1 : 0;
            const actual = actualLabels[index];
            if (predicted === 1 && actual === 1) {
                truePositive++;
            } else if (predicted === 0 && actual === 0) {
                trueNegative++;
            } else if (predicted === 1 && actual === 0) {
                falsePositive++;
            } else {
                falseNegative++;
            }
        });
        const total = actualLabels.length;
        const accuracy = (truePositive + trueNegative) / total;
        const precision = truePositive + falsePositive === 0 ? 0 : truePositive / (truePositive + falsePositive);
        const recall = truePositive + falseNegative === 0 ? 0 : truePositive / (truePositive + falseNegative);
        //Testing in terminal until able to get onto Tracking Data Page
        console.log("\nTEST RESULTS");
        console.log("------------------------------");
        console.log("Accuracy:", (accuracy * 100).toFixed(2) + "%");
        console.log("Precision:", (precision * 100).toFixed(2) + "%");
        console.log("Recall:", (recall * 100).toFixed(2) + "%");

        console.log("\nConfusion Matrix");
        console.log("True positives:", truePositive);
        console.log("True negatives:", trueNegative);
        console.log("False positives:", falsePositive);
        console.log("False negatives:", falseNegative);

        predictionTensor.dispose();

        //Save trained model
        fs.mkdirSync(MODEL_DIRECTORY, {
            recursive: true
        });
        const modelJsonPath = path.join(
            MODEL_DIRECTORY,
            "model.json"
        );
        const weightsPath = path.join(
            MODEL_DIRECTORY,
            "group1-shard1of1.bin"
        );
        console.log("Saving model to:", MODEL_DIRECTORY);
        await model.save(
            tf.io.withSaveHandler(async (artifacts) => {
                const weightsBuffer = Buffer.from(artifacts.weightData);
                const modelJson = {
                    format: artifacts.format || "layers-model",
                    generatedBy: artifacts.generatedBy || "TensorFlow.js",
                    convertedBy: artifacts.convertedBy || null,
                    modelTopology: artifacts.modelTopology,
                    weightsManifest: [
                        {
                            paths: ["group1-shard1of1.bin"],
                            weights: artifacts.weightSpecs || []
                        }
                    ]
                };
                await fs.promises.writeFile(modelJsonPath, JSON.stringify(modelJson, null, 2), "utf8");
                await fs.promises.writeFile(weightsPath,weightsBuffer);
                return {
                    modelArtifactsInfo: {
                        dateSaved: new Date(),
                        modelTopologyType: "JSON",
                        modelTopologyBytes: Buffer.byteLength(JSON.stringify(artifacts.modelTopology)),
                        weightSpecsBytes: Buffer.byteLength(JSON.stringify(artifacts.weightSpecs || [])),
                        weightDataBytes: weightsBuffer.length
                    }
                };
            })
        );
        const preprocessing = {
            features: FEATURES,
            means: normalization.means,
            standardDeviations: normalization.standardDeviations,
            classificationThreshold: 0.5,
            datasetType: datasetType,
            labelDescription: datasetType === "synthetic"
                ? "Labels created using a synthetic engagement formula."
                : "Labels created using actual product interactions."
        };

        fs.writeFileSync(
            path.join(MODEL_DIRECTORY, "preprocessing.json"),
            JSON.stringify(preprocessing, null, 2)
        );

        //Save a readable training report
        const report = {
            dataset: path.basename(DATA_PATH),
            datasetType: datasetType,
            totalExamples: examples.length,
            trainingExamples: trainingExamples.length,
            validationExamples: validationExamples.length,
            testExamples: testExamples.length,
            epochsCompleted: completedEpochs,
            trainingLoss: finalLoss,
            testMetrics: {accuracy, precision, recall},
            confusionMatrix: {
                truePositive,
                trueNegative,
                falsePositive,
                falseNegative
            },
            syntheticDataWarning: datasetType === "synthetic"
                ? "These metrics measure performance on synthetic data, not real visitor behavior."
                : null
        };

        fs.writeFileSync(
            path.join(MODEL_DIRECTORY, "training-report.json"),
            JSON.stringify(report, null, 2)
        );

        console.log("\nModel saved successfully!");
        console.log("Saved to:", MODEL_DIRECTORY);

    } finally {
        trainXs.dispose();
        trainYs.dispose();
        validationXs.dispose();
        validationYs.dispose();
        testXs.dispose();
        model.dispose();
    }
}

tf.setBackend("cpu")
    .then(() => tf.ready())
    .then(main)
    .catch(error => {
        console.error("\nTraining failed:");
        console.error(error);
        process.exitCode = 1;
    });