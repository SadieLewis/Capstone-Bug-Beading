//loads model, processed training data, processes product data, produces engagement score and classification (high or low)
const tf = require("@tensorflow/tfjs");
const fs = require("fs");
const path = require("path");

//Currently uses synthetic model for testing purposes
const MODEL_DIRECTORY = path.join(
    __dirname,
    "models",
    "engagement-model"
);

const MODEL_JSON_PATH = path.join(
    MODEL_DIRECTORY,
    "model.json"
);

const PREPROCESSING_PATH = path.join(
    MODEL_DIRECTORY,
    "preprocessing.json"
);

const PRODUCT_CATALOG_PATH = path.join(
    __dirname,
    "products.json"
);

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

const OBSERVATIONS_PATH = path.join(
    __dirname,
    "product-observations.json"
);

const PREDICTIONS_PATH = path.join(
    __dirname,
    "predictions.json"
);
//version 2 bc second try at this, versus synthetic 1
const MODEL_VERSION = "engagement-model-v2";

async function loadSavedModel() {
    if (!fs.existsSync(MODEL_JSON_PATH)) {
        throw new Error(
            'Model file not found: ${MODEL_JSON_PATH}'
        );
    }
    const modelJson = JSON.parse(
        fs.readFileSync(MODEL_JSON_PATH, "utf8")
    );
    const manifest = modelJson.weightsManifest;
    if (!Array.isArray(manifest) || manifest.length === 0) {
        throw new Error("The model has no weight manifest.");
    }
    const weightBuffers = [];
    for (const group of manifest) {
        for (const weightFile of group.paths) {
            const weightPath = path.join(
                MODEL_DIRECTORY,
                weightFile
            );
            if (!fs.existsSync(weightPath)) {
                throw new Error(
                    'Model weight file not found: ${weightPath}'
                );
            }
            weightBuffers.push(
                fs.readFileSync(weightPath)
            );
        }
    }

    const combinedWeights = Buffer.concat(weightBuffers);

    const weightData = combinedWeights.buffer.slice(
        combinedWeights.byteOffset,
        combinedWeights.byteOffset +
            combinedWeights.byteLength
    );

    const weightSpecs = manifest.flatMap(
        group => group.weights
    );

    //Custom loader 
    const model = await tf.loadLayersModel({
        async load() {
            return {
                modelTopology: modelJson.modelTopology,
                weightSpecs,
                weightData,
                format: modelJson.format,
                generatedBy: modelJson.generatedBy,
                convertedBy: modelJson.convertedBy
            };
        }
    });
    return model;
}

function loadPreprocessing() {
    if (!fs.existsSync(PREPROCESSING_PATH)) {
        throw new Error(
            `Preprocessing file not found: ${PREPROCESSING_PATH}`
        );
    }
    const preprocessing = JSON.parse(
        fs.readFileSync(PREPROCESSING_PATH, "utf8")
    );
    if (
        !Array.isArray(preprocessing.features) ||
        !Array.isArray(preprocessing.means) ||
        !Array.isArray(preprocessing.standardDeviations)
    ) {
        throw new Error(
            "The preprocessing file has an invalid structure."
        );
    }
    if (
        preprocessing.features.length !== FEATURES.length ||
        preprocessing.means.length !== FEATURES.length ||
        preprocessing.standardDeviations.length !== FEATURES.length
    ) {
        throw new Error(
            "The preprocessing feature counts do not match."
        );
    }
    FEATURES.forEach((feature, index) => {
        if (preprocessing.features[index] !== feature) {
            throw new Error(
                'Feature mismatch at position ${index}: ${feature}'
            );
        }
    });
    return preprocessing;
}

function prepareInput(sample, preprocessing) {
    const normalizedValues = FEATURES.map(
        (feature, index) => {
            const value = sample[feature];
            if (!Number.isFinite(value)) {
                throw new Error(
                    'Invalid value for ${feature} in product ${sample.productName} (ID: ${sample.productId}).'
                );
            }
            const mean = preprocessing.means[index];
            const standardDeviation = preprocessing.standardDeviations[index];
            if (
                !Number.isFinite(mean) ||
                !Number.isFinite(standardDeviation) ||
                standardDeviation <= 0
            ) {
                throw new Error(
                    'Invalid normalization setting for ${feature}.'
                );
            }
            //calculate
            return (value - mean) / standardDeviation;
        }
    );

    return tf.tensor2d(
        [normalizedValues],
        [1, FEATURES.length]
    );
}

function loadProductCatalog() {
    if (!fs.existsSync(PRODUCT_CATALOG_PATH)) {
        throw new Error(
            "Product catalog not found. Run the training data export first."
        );
    }
    const products = JSON.parse(
        fs.readFileSync(PRODUCT_CATALOG_PATH, "utf8")
    );
    if (!Array.isArray(products)) {
        throw new Error("Invalid product catalog.");
    }
    return new Map(
        products.map(product => [product.productId, product])
    );
}

function loadLiveObservations() {
    if (!fs.existsSync(OBSERVATIONS_PATH)) {
        throw new Error(
            "Product observations not found. Run the ASP.NET export first."
        );
    }
    const observations = JSON.parse(
        fs.readFileSync(OBSERVATIONS_PATH, "utf8")
    );
    if (!Array.isArray(observations) || observations.length === 0) {
        throw new Error(
            "No product observations were found."
        );
    }
    observations.forEach((product, index) => {
        if (
            !Number.isInteger(product.productId) ||
            product.productId <= 0
        ) {
            throw new Error(
                'Invalid Product ID at observation ${index}.'
            );
        }
        if (
            typeof product.productName !== "string" ||
            product.productName.trim() === ""
        ) {
            throw new Error(
                'Missing product name at observation ${index}.'
            );
        }
    });
    return observations;
}

async function main() {
    const preprocessing = loadPreprocessing();
    const observations = loadLiveObservations();
    console.log("Live observations loaded:", observations.length);
    console.log("Loading saved engagement model...");
    const model = await loadSavedModel();
    console.log("Model loaded successfully!\n");
    const predictions = [];
    const threshold = preprocessing.classificationThreshold ?? 0.5;
    const predictionDateUtc = new Date().toISOString();
    try {
        for (const product of observations) {
            const inputTensor = prepareInput(
                product,
                preprocessing
            );
            try {
                const predictionTensor = model.predict(inputTensor);
                try {
                    const output = await predictionTensor.data();
                    const score = output[0];
                    const predictedHighEngagement = score >= threshold;
                    const prediction = {
                        productId: product.productId,
                        productName: product.productName,
                        predictionDateUtc,
                        observationStartUtc: product.observationStartUtc,
                        observationEndUtc: product.observationEndUtc,
                        engagementScore: Number(score.toFixed(6)),
                        predictedHighEngagement,
                        modelVersion: MODEL_VERSION,
                        //for now, will change -- update: trying to change
                        trainingDataType: preprocessing.datasetType === "real" ? "Real" : "Synthetic"
                    };
                    predictions.push(prediction);
                    console.log("--------------------------------");
                    console.log("Product:", product.productName);
                    console.log("Product ID:", product.productId);
                    console.log("Model Score:", score.toFixed(4));
                    console.log("Predicted Engagement:", predictedHighEngagement ? "High Engagement" : "Low Engagement");
                    console.log("Training Data: ", preprocessing.datasetType);
                } finally {
                    predictionTensor.dispose();
                }
            } finally {
                inputTensor.dispose();
            }
        }
        //Save all predictions here
        fs.writeFileSync(
            PREDICTIONS_PATH,
            JSON.stringify(predictions, null, 2),
            "utf8"
        );
        console.log("\n--------------------------------");
        console.log("Live prediction process completed.");
        console.log("Products processed:", predictions.length);
        console.log("Predictions saved to:", PREDICTIONS_PATH);
    } finally {
        model.dispose();
    }
}

tf.setBackend("cpu")
    .then(() => tf.ready())
    .then(main)
    .catch(error => {
        console.error("\nPrediction failed:");
        console.error(error);
        process.exitCode = 1;
    });